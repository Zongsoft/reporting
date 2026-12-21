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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Rendering;

namespace Zongsoft.Reporting.Tests.Rendering;

public class OutputConsumptionTests
{
	#region 测试数据
	private readonly RenderInput _input;
	private readonly RenderRequest _request;
	private readonly ResultSchema _schema = new([new("name", "Name", FieldType.String, false, FieldRole.Detail)]);
	private int _opens;

	public OutputConsumptionTests()
	{
		var snapshot = new SnapshotManifest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "daily", 1, [new("rows", _schema, 2)]);
		_request = new(snapshot.WorkspaceId, snapshot.RunId, Guid.NewGuid(), snapshot.SnapshotId, "daily", 1, "test", 1);
		var lease = new OutputLease(Guid.NewGuid(), _request, DateTimeOffset.MaxValue);
		_input = new(snapshot, lease.Id, _ => ValueTask.FromResult<OutputLease?>(lease), (name, token) =>
		{
			token.ThrowIfCancellationRequested();
			_opens++;
			return new[] { new RecordBatch(_schema, [["A"], ["B"]]) }.ToAsyncEnumerable();
		});
	}
	#endregion

	#region 完整性
	[Theory]
	[InlineData("none")]
	[InlineData("unopened")]
	[InlineData("partial")]
	[InlineData("ignored")]
	[InlineData("second")]
	public async Task RejectsAbandonedOrRejectedRecordReads(string mode)
	{
		using var stream = new MemoryStream();
		var output = new ReportOutput.Records("test", async (input, destination, cancellation) =>
		{
			if(mode == "none")
				return;
			if(mode == "ignored")
				Assert.Throws<InvalidDataException>(() => input.ReadResultAsync("unknown", cancellation));

			var rows = input.ReadResultAsync("rows", cancellation);

			if(mode == "unopened")
				return;

			if(mode == "partial")
				Assert.Equal(2, (await rows.FirstAsync(cancellation)).Rows.Length);
			else
				Assert.Equal(2, (await rows.SingleAsync(cancellation)).Rows.Length);

			if(mode == "second")
				await Assert.ThrowsAsync<InvalidDataException>(() => rows.SingleAsync(cancellation).AsTask());

			destination.WriteByte(1);
		});

		await Assert.ThrowsAsync<InvalidDataException>(() => ReportRenderer.RenderAsync(_request, _input, output, stream,
			cancellation: TestContext.Current.CancellationToken).AsTask());
		Assert.True(stream.CanWrite);
		Assert.Equal(mode is "none" or "unopened" ? 0 : 1, _opens);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task RequiresPageAndLayoutReadersToFinish(bool pages)
	{
		using var stream = new MemoryStream();
		var output = new ReportOutput.Pages("test", async (source, _, cancellation) =>
		{
			if(pages)
				await source.FirstAsync(cancellation);
			else
				await source.SingleAsync(cancellation);
		});

		await Assert.ThrowsAsync<InvalidDataException>(() =>
			ReportRenderer.RenderAsync(_request, _input, output, stream, Layout, TestContext.Current.CancellationToken).AsTask());

		async IAsyncEnumerable<ReportPage> Layout(RenderInput input, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellation)
		{
			var result = input.ReadResultAsync("rows", cancellation);
			if(pages)
				await result.SingleAsync(cancellation);
			else
				await result.FirstAsync(cancellation);

			yield return new(1, 10, 10, []);
		}
	}

	[Fact]
	public async Task AcceptsIndependentReadsAndClosesAccessAtTheEnd()
	{
		using var stream = new MemoryStream();
		RenderInput? borrowed = null;
		var output = new ReportOutput.Records("test", async (input, _, cancellation) =>
		{
			borrowed = input;
			for(int i = 0; i < 2; i++)
				Assert.Equal(2, (await input.ReadResultAsync("rows", cancellation).SingleAsync(cancellation)).Rows.Length);
		});
		var token = TestContext.Current.CancellationToken;
		await ReportRenderer.RenderAsync(_request, _input, output, stream, cancellation: token);
		Assert.Equal(2, _opens);
		Assert.Throws<InvalidDataException>(() => borrowed!.ReadResultAsync("rows", token));
	}
	#endregion
}
