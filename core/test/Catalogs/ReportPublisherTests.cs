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

using Zongsoft.Common;
using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Tests.Catalogs;

public class ReportPublisherTests
{
	#region 测试数据
	private readonly MemoryReportRepository _repository = new();
	private readonly Guid _workspace = Guid.NewGuid();

	private sealed class Source(string extension) : ReportDescriptorBase("source", "regionalDaily", extension)
	{
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default)
		{
			cancellation.ThrowIfCancellationRequested();
			return ValueTask.FromResult(typeof(ReportPublisherTests).Assembly.GetManifestResourceStream("regionalDaily." + this.Type)!);
		}
	}
	#endregion

	#region 发布条件
	[Theory]
	[InlineData("rptj")]
	[InlineData("rptx")]
	public async Task VerifiesApprovalAndReplaysTheOriginalIntentAfterReplacement(string extension)
	{
		var token = TestContext.Current.CancellationToken;
		var state = await _repository.SaveAsync(_workspace, "daily", 0, new Source(extension), token);
		var unapproved = new ReportPublisher(_repository);
		var rejected = await unapproved.PublishAsync(state, Guid.NewGuid(), cancellation: token);
		Assert.False(rejected.Succeeded);
		Assert.Equal("ReportDefinitionInvalid", rejected.Code);
		Assert.Contains(rejected.Diagnostics, error => error.Stage == ReportDiagnosticStage.Compilation);
		Assert.Null(await _repository.FindAsync(rejected.Request, token));
		Assert.Null(await _repository.GetPublicationAsync(_workspace, "daily", token));

		var dependencies = new ReportCompiler.Dependencies(functions: [ReportCompiler.Dependencies.Function.Compare]);
		var publisher = new ReportPublisher(_repository, dependencies);
		var mismatch = await publisher.PublishAsync(state, Guid.NewGuid(), Checksum.Compute("SHA256", "unknown"u8), token);
		Assert.Equal("ReportDependencyChanged", mismatch.Code);
		Assert.Null(await _repository.GetPublicationAsync(_workspace, "daily", token));

		var definition = (await ReportDefinitionReader.ReadAsync(new Source(extension), token)).Definition!;
		var plan = ReportCompiler.Compile(definition, dependencies, token).Plan!;
		var original = new Request(state, Guid.NewGuid(), plan.DependencyDigest);
		var first = await publisher.PublishAsync(original, token);
		Assert.True(first.Succeeded, first.Code);
		Assert.Null(first.Code);
		Assert.Empty(first.Diagnostics);
		Assert.True(first.Receipt.Matches(original));
		var current = (await _repository.GetPublicationAsync(_workspace, "daily", token))!;
		Assert.Equal(state.DraftDigest, current.Manifest.DefinitionDigest);
		Assert.Equal(ReportCompiler.EngineVersion, current.Manifest.EngineVersion);
		Assert.True(current.Manifest.Matches(plan));
		Assert.Equal("builtin/compare", Assert.Single(current.Manifest.Dependencies).Identity.Id);

		var changed = await _repository.SaveAsync(_workspace, "daily", 1, new Source(extension == "rptj" ? "rptx" : "rptj"), token);
		var second = await publisher.PublishAsync(changed, Guid.NewGuid(), cancellation: token);
		Assert.True(second.Succeeded);
		Assert.Equal(2, second.Receipt.PublicationVersion);
		Assert.Same(first.Receipt, (await unapproved.PublishAsync(original, token)).Receipt);
		Assert.Equal("ReportOperationConflict", (await publisher.PublishAsync(state, original.OperationId, cancellation: token)).Code);
		Assert.Equal("ReportDraftChanged", (await publisher.PublishAsync(state, Guid.NewGuid(), cancellation: token)).Code);
		Assert.Equal("ReportPublicationChanged", (await publisher.PublishAsync(changed, Guid.NewGuid(), cancellation: token)).Code);
		Assert.Equal(2, (await _repository.GetPublicationAsync(_workspace, "daily", token))!.Manifest.PublicationVersion);
	}

	[Fact]
	public async Task CancellationBeforePublishingLeavesNoReceipt()
	{
		var token = TestContext.Current.CancellationToken;
		var state = await _repository.SaveAsync(_workspace, "daily", 0, new Source("rptj"), token);
		var request = new Request(state, Guid.NewGuid());
		var publisher = new ReportPublisher(_repository);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publisher.PublishAsync(request, new CancellationToken(true)).AsTask());
		Assert.Null(await _repository.FindAsync(request, token));
		Assert.Null(await _repository.GetPublicationAsync(_workspace, "daily", token));
	}

	[Fact]
	public void RejectsInconsistentReceiptsAndInvalidIdentities()
	{
		var digest = Checksum.Compute("SHA256", "draft"u8);
		var state = new State(_workspace, "daily", 1, digest, 2);
		var request = new Request(state, Guid.NewGuid(), digest);
		var time = DateTimeOffset.UtcNow;
		Assert.Throws<ArgumentException>(() => new State(Guid.Empty, "daily", 1, digest, 0));
		Assert.Throws<ArgumentException>(() => new State(_workspace, " daily", 1, digest, 0));
		Assert.Throws<ArgumentException>(() => new State(_workspace, "daily", 1, default, 0));
		Assert.Throws<ArgumentException>(() => new Request(state, Guid.Empty));
		Assert.Throws<InvalidDataException>(() => Receipt.Restore(request, 2, digest, time));
		Assert.Throws<InvalidDataException>(() => Receipt.Restore(request, 3, digest, time.ToOffset(TimeSpan.FromHours(8))));
		Assert.Throws<InvalidDataException>(() => Receipt.Restore(request, 3, Checksum.Compute("SHA256", "another"u8), time));
		var receipt = Receipt.Restore(request, 3, digest, time);
		Assert.False(receipt.Matches(new Request(state, request.OperationId)));
		Assert.Equal(Status.Undetermined, Result.Confirm(new Request(state, Guid.NewGuid()), receipt).Status);
		Assert.Equal(Status.Aborted, Result.Reject(request, "ReportCommitAborted").Status);
	}
	#endregion
}
