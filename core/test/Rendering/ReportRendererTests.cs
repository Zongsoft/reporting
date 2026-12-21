/*
 *   _____                                ______
 *  /_   /  ____  ____  ____  _________  / __/ /_
 *    / /  / __ \/ __ \/ __ \/ ___/ __ \/ /_/ __/
 *   / /__/ /_/ / / / / /_/ /\_ \/ /_/ / __/ /_
 *  /____/\____/_/ /_/\__  /____/\____/_/  \__/
 *                   /____/
 *
 * Authors:
 *   Zongsoft Studio
 *
 * Copyright (c) Zongsoft Studio. All rights reserved.
 *
 * Licensed under the MIT License (see LICENSE).
 */

using System.Text;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Rendering;

namespace Zongsoft.Reporting.Tests.Rendering;

public class ReportRendererTests
{
	private readonly RenderInput _input;
	private readonly RenderRequest _request;
	private readonly OutputLease _lease;
	private OutputLease? _current;

	public ReportRendererTests()
	{
		var snapshot = new SnapshotManifest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "sales", 3, []);
		_request = new RenderRequest(snapshot.WorkspaceId, snapshot.RunId, Guid.NewGuid(), snapshot.SnapshotId, "sales", 3, "pdf", 1);
		_lease = new OutputLease(Guid.NewGuid(), _request, DateTimeOffset.MaxValue);
		_current = _lease;
		_input = new RenderInput(snapshot, _lease.Id, _ => ValueTask.FromResult<OutputLease?>(_current),
			(_, _) => throw new InvalidDataException("Unexpected read."));
	}

	[Fact]
	public async Task DataOutputsBypassPageLayout()
	{
		using var stream = new MemoryStream();
		var request = this.CreateRequest(format: "csv");
		_current = this.CreateLease(request: request);
		var output = new ReportOutput.Records("CSV", (input, destination, _) =>
		{
			Assert.Same(_input.Snapshot, input.Snapshot);
			destination.WriteByte(1);
			return ValueTask.CompletedTask;
		});
		await ReportRenderer.RenderAsync(request, _input, output, stream,
			(_, _) => throw new InvalidOperationException("Unexpected layout."), TestContext.Current.CancellationToken);
		Assert.True(stream.CanWrite);
		Assert.Equal(1, stream.Length);
	}

	[Fact]
	public async Task PageOutputConsumesLaidOutElements()
	{
		using var stream = new MemoryStream();
		var page = new ReportPage(1, 210000, 297000, [new TextElement("title")]);
		var output = new ReportOutput.Pages("pdf", async (pages, destination, token) =>
		{
			Assert.Same(page, await pages.SingleAsync(token));
			destination.WriteByte(1);
		});
		await ReportRenderer.RenderAsync(_request, _input, output, stream, (_, _) => new[] { page }.ToAsyncEnumerable(), TestContext.Current.CancellationToken);
		Assert.Equal(1, stream.Length);
	}

	[Fact]
	public async Task SeparateOutputsCanReadAllRowsFromTheSameSnapshot()
	{
		var schema = new ResultSchema([new("region", "区域", FieldType.String, false, FieldRole.Dimension)]);
		var original = new RecordBatch(schema, [["东区"], ["西区"]]);
		var snapshot = new SnapshotManifest(_request.WorkspaceId, _request.RunId, _request.SnapshotId, _request.ReportId,
			_request.Revision, [new("sales", schema, original.Rows.Length)]);
		var output = new ReportOutput.Records("csv", async (input, destination, token) =>
		{
			var batch = await input.ReadResultAsync("sales", token).SingleAsync(token);
			foreach(var row in batch.Rows)
				await destination.WriteAsync(Encoding.UTF8.GetBytes($"{row[0]}\n"), token);
		});

		foreach(var request in new[]
		{
			this.CreateRequest(format: "csv"),
			this.CreateRequest(outputId: Guid.NewGuid(), format: "csv"),
		})
		{
			var lease = this.CreateLease(id: Guid.NewGuid(), request: request);
			var input = new RenderInput(snapshot, lease.Id, _ => ValueTask.FromResult<OutputLease?>(lease), (name, _) =>
			{
				Assert.Equal("sales", name);
				return new[] { original }.ToAsyncEnumerable();
			});

			using var stream = new MemoryStream();
			await ReportRenderer.RenderAsync(request, input, output, stream, cancellation: TestContext.Current.CancellationToken);
			Assert.Equal("东区\n西区\n", Encoding.UTF8.GetString(stream.ToArray()));
		}
	}

	[Fact]
	public async Task ASharedSnapshotCannotAuthorizeAnotherOutputOrAttempt()
	{
		using var stream = new MemoryStream();
		var output = new ReportOutput.Records("pdf", (_, _, _) => throw new InvalidDataException("Unexpected write."));
		var token = TestContext.Current.CancellationToken;

		foreach(var request in new[]
		{
			this.CreateRequest(runId: Guid.NewGuid()),
			this.CreateRequest(outputId: Guid.NewGuid()),
			this.CreateRequest(attempt: 2),
			this.CreateRequest(format: "csv"),
		})
			await Assert.ThrowsAsync<InvalidOperationException>(() =>
				ReportRenderer.RenderAsync(request, _input, output, stream, cancellation: token).AsTask());

		Assert.Equal(0, stream.Length);
	}

	[Fact]
	public async Task ReplacedExpiredOrRevokedLeasesCannotStartLayout()
	{
		using var stream = new MemoryStream();
		var output = new ReportOutput.Pages("pdf", (_, _, _) => throw new InvalidDataException("Unexpected write."));

		foreach(var lease in new OutputLease?[]
		{
			null,
			this.CreateLease(id: Guid.NewGuid()),
			this.CreateLease(expiresAt: DateTimeOffset.MinValue),
		})
		{
			_current = lease;
			await Assert.ThrowsAsync<InvalidOperationException>(() =>
				ReportRenderer.RenderAsync(_request, _input, output, stream,
					(_, _) => throw new InvalidDataException("Unexpected layout."), TestContext.Current.CancellationToken).AsTask());
		}

		Assert.Equal(0, stream.Length);
	}

	[Fact]
	public async Task LateWorkerCannotFinishAfterTakeoverButRetryCanReuseTheSnapshot()
	{
		using var temporary = new MemoryStream();
		var retry = this.CreateRequest(attempt: 2);
		var replacement = this.CreateLease(id: Guid.NewGuid(), request: retry);
		var output = new ReportOutput.Records("pdf", (_, destination, _) =>
		{
			destination.WriteByte(1);
			_current = replacement;
			return ValueTask.CompletedTask;
		});
		var token = TestContext.Current.CancellationToken;
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			ReportRenderer.RenderAsync(_request, _input, output, temporary, cancellation: token).AsTask());
		Assert.Equal(1, temporary.Length);
		Assert.True(temporary.CanWrite);

		using var result = new MemoryStream();
		var input = new RenderInput(_input.Snapshot, replacement.Id, _ => ValueTask.FromResult<OutputLease?>(_current), _input.ReadResultAsync);
		await ReportRenderer.RenderAsync(retry, input, output, result, cancellation: token);
		Assert.Equal(1, result.Length);
	}

	[Fact]
	public async Task RevokedReportAccessRejectsCompletedPages()
	{
		using var temporary = new MemoryStream();
		var output = new ReportOutput.Pages("pdf", (_, destination, _) =>
		{
			destination.WriteByte(1);
			_current = null;
			return ValueTask.CompletedTask;
		});
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			ReportRenderer.RenderAsync(_request, _input, output, temporary,
				(_, _) => AsyncEnumerable.Empty<ReportPage>(), TestContext.Current.CancellationToken).AsTask());
		Assert.Equal(1, temporary.Length);
	}

	[Fact]
	public async Task CancellationDuringLeaseLookupPreventsOutput()
	{
		using var stream = new MemoryStream();
		using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var input = new RenderInput(_input.Snapshot, _lease.Id, token =>
		{
			Assert.Equal(source.Token, token);
			source.Cancel();
			return ValueTask.FromResult<OutputLease?>(_lease);
		}, _input.ReadResultAsync);
		var output = new ReportOutput.Records("pdf", (_, _, _) => throw new InvalidDataException("Unexpected write."));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			ReportRenderer.RenderAsync(_request, input, output, stream, cancellation: source.Token).AsTask());
		Assert.Equal(0, stream.Length);
	}

	[Fact]
	public async Task InvalidRequestsFailBeforeWriting()
	{
		using var stream = new MemoryStream();
		var output = new ReportOutput.Pages("pdf", (_, _, _) => throw new InvalidDataException("Unexpected output."));
		await Assert.ThrowsAsync<InvalidOperationException>(() => Run(_request, TestContext.Current.CancellationToken));
		await Assert.ThrowsAsync<NotSupportedException>(() => ReportRenderer.RenderAsync(_request, _input,
			new ReportOutput.Pages("csv", output.WriteAsync), stream, cancellation: TestContext.Current.CancellationToken).AsTask());
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			ReportRenderer.RenderAsync(this.CreateRequest(snapshotId: Guid.NewGuid()), _input, output, stream,
				(_, _) => throw new InvalidDataException("Unexpected layout."), TestContext.Current.CancellationToken).AsTask());
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Run(this.CreateRequest(attempt: 0), TestContext.Current.CancellationToken));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(_request, new CancellationToken(true)));
		Assert.Equal(0, stream.Length);

		Task Run(RenderRequest request, CancellationToken cancellation) =>
			ReportRenderer.RenderAsync(request, _input, output, stream, cancellation: cancellation).AsTask();
	}

	private RenderRequest CreateRequest(Guid? runId = null, Guid? outputId = null, Guid? snapshotId = null,
		string? format = null, int? attempt = null) =>
		new(_request.WorkspaceId, runId ?? _request.RunId, outputId ?? _request.OutputId, snapshotId ?? _request.SnapshotId,
			_request.ReportId, _request.Revision, format ?? _request.Format, attempt ?? _request.Attempt);

	private OutputLease CreateLease(Guid? id = null, RenderRequest? request = null, DateTimeOffset? expiresAt = null) =>
		new(id ?? _lease.Id, request ?? _lease.Request, expiresAt ?? _lease.ExpiresAt);

	private sealed class TextElement(string id) : ReportElement(id, 0, 0, 50000, 10000);
}
