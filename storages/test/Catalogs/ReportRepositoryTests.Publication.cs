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

using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Storages.Catalogs;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Storages.Tests.Catalogs;

partial class ReportRepositoryTests
{
	#region 原子提交
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AuditFailureRollsBackReplacementAndAllowsRetry(bool skip)
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = this.CreateAccess();
		var repository = new ReportRepository(access, ACTOR);
		Assert.Equal(IReportRepository.Capabilities.Persistent | IReportRepository.Capabilities.PublicationAudit, repository.Features);
		var state = await repository.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptj"), token);
		var first = await Publisher(repository).PublishAsync(state, Guid.NewGuid(), cancellation: token);
		Assert.True(first.Succeeded, first.Code);
		Assert.NotNull(first.Receipt);
		var previous = await repository.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(previous);
		var verifier = (IReportRepository.IPublicationVerifier)repository;
		Assert.True(await verifier.IsCurrentAsync(previous.Manifest, previous.Type, token));

		var changed = await repository.SaveAsync(_workspace, REPORT, state.DraftVersion, new Source("snapshotView.rptx"), token);
		Assert.Equal(1, changed.PublicationVersion);
		var request = new Request(changed, Guid.NewGuid());

		// 在替换发布头、清单和写入回执之后，使最后的审计登记失败。
		var timing = skip ? "BEFORE" : "AFTER";
		var failure = skip ? "IGNORE" : "ABORT, 'forced rollback'";
		await this.ExecuteAsync($"""
			CREATE TRIGGER InterruptPublication {timing} INSERT ON Reporting_ReportAudit
			WHEN NEW.PublicationVersion = 2
				AND EXISTS (SELECT 1 FROM Reporting_ReportPublication WHERE PublicationVersion = 2)
				AND EXISTS (SELECT 1 FROM Reporting_ReportReceipt WHERE OperationId = NEW.OperationId)
				AND NOT EXISTS (SELECT 1 FROM Reporting_ReportDependencyUse)
				AND NOT EXISTS (SELECT 1 FROM Reporting_ReportDependency)
			BEGIN SELECT RAISE({failure}); END;
			""", token);

		var failed = await Publisher(repository).PublishAsync(request, token);
		Assert.Equal(Status.Aborted, failed.Status);
		Assert.Equal("ReportCommitAborted", failed.Code);
		Assert.Null(failed.Receipt);

		// 用另一访问器和独立连接核实提交前的全部事实，旧稿仍然可打开。
		await using var fresh = this.CreateAccess();
		var reopened = new ReportRepository(fresh, ACTOR);
		var draft = await reopened.GetDraftAsync(_workspace, REPORT, token);
		Assert.NotNull(draft);
		Assert.Equal(changed, draft.State);
		Assert.Equal(await ReadAsync(new Source("snapshotView.rptx"), token), await ReadAsync(draft, token));
		Assert.Null(await reopened.FindAsync(request, token));
		var receipt = await reopened.FindAsync(first.Request, token);
		Assert.NotNull(receipt);
		Assert.Equal(first.Receipt.PublishedTime, receipt.PublishedTime);
		Assert.True(receipt.Matches(first.Request));
		var audits = (IReportAuditRepository)reopened;
		await VerifyAuditAsync(audits, ACTOR, receipt, token);
		Assert.Null(await audits.GetAsync(Guid.NewGuid(), REPORT, 1, token));
		Assert.Null(await audits.GetAsync(_workspace, "Daily", 1, token));
		Assert.Null(await audits.GetAsync(_workspace, REPORT, 2, token));

		var restored = await reopened.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(restored);
		Assert.Equal("rptj", restored.Type);
		Assert.Equal(1, restored.Manifest.PublicationVersion);
		Assert.Equal(state.DraftDigest, restored.Manifest.DefinitionDigest);
		Assert.Equal(receipt.DependencyDigest, restored.Manifest.DependencyDigest);
		var dependency = Assert.Single(restored.Manifest.Dependencies);
		Assert.Equal(new ReportManifest.Key(ReportManifest.Kind.Function, "builtin/compare", 1), dependency.Identity);
		var use = Assert.Single(restored.Manifest.Uses);
		Assert.Equal(dependency.Identity, use.Target);
		Assert.Equal("comparison", Assert.Single(use.Path));
		var original = await ReadAsync(new Source("regionalDaily.rptj"), token);
		Assert.Equal(original, await ReadAsync(restored, token));
		Assert.Equal(original, await ReadAsync(previous, token));
		await this.VerifyRowsAsync(1, 1, token);

		await this.ExecuteAsync("DROP TRIGGER InterruptPublication", token);
		var retry = await Publisher(reopened).PublishAsync(request, token);
		Assert.True(retry.Succeeded, retry.Code);
		Assert.NotNull(retry.Receipt);
		Assert.Equal(2, retry.Receipt.PublicationVersion);
		Assert.True(retry.Receipt.Matches(request));
		await VerifyAuditAsync(audits, ACTOR, retry.Receipt, token);
		Assert.False(await verifier.IsCurrentAsync(previous.Manifest, previous.Type, token));
		await ConflictAsync("ReportPublicationChanged", () => previous.OpenAsync(token).AsTask());

		var current = await repository.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(current);
		Assert.Equal(2, current.Manifest.PublicationVersion);
		Assert.Equal("rptx", current.Type);
		Assert.Equal(changed.DraftDigest, current.Manifest.DefinitionDigest);
		Assert.Equal(retry.Receipt.DependencyDigest, current.Manifest.DependencyDigest);
		Assert.Empty(current.Manifest.Dependencies);
		Assert.Empty(current.Manifest.Uses);
		Assert.Equal(await ReadAsync(draft, token), await ReadAsync(current, token));
		await this.VerifyRowsAsync(2, 0, token);
	}
	#endregion

	#region 并发与幂等
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ConcurrentPublicationAdvancesOnce(bool sameOperation)
	{
		var token = TestContext.Current.CancellationToken;
		await using var left = this.CreateAccess();
		await using var right = this.CreateAccess();
		var first = new ReportRepository(left, ACTOR);
		var second = new ReportRepository(right, ACTOR);
		var state = await first.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptx"), token);
		var request = new Request(state, Guid.NewGuid());
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var pending = Task.WhenAll(SubmitAsync(first, request), SubmitAsync(second, sameOperation ? request : new Request(state, Guid.NewGuid())));
		gate.SetResult();
		var results = await pending;

		if(sameOperation)
		{
			Assert.All(results, result => Assert.True(result.Succeeded, result.Code));
			Assert.Equal(results[0].Receipt!.PublishedTime, results[1].Receipt!.PublishedTime);
		}
		else
		{
			var rejected = Assert.Single(results, result => !result.Succeeded);
			Assert.Equal("ReportPublicationChanged", rejected.Code);
			Assert.Null(await first.FindAsync(rejected.Request, token));
		}

		var accepted = results.First(result => result.Succeeded);
		var receipt = await second.FindAsync(accepted.Request, token);
		Assert.NotNull(receipt);
		Assert.True(receipt.Matches(accepted.Request));
		Assert.Equal(1, receipt.PublicationVersion);
		var current = await first.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(current);
		Assert.Equal(receipt.PublicationVersion, current.Manifest.PublicationVersion);
		Assert.Equal(receipt.DependencyDigest, current.Manifest.DependencyDigest);
		Assert.Equal(await ReadAsync(new Source("regionalDaily.rptx"), token), await ReadAsync(current, token));
		await this.VerifyRowsAsync(1, 1, token);

		async Task<Result> SubmitAsync(ReportRepository target, Request submission)
		{
			await gate.Task.WaitAsync(token);
			return await Publisher(target).PublishAsync(submission, token);
		}
	}

	[Fact]
	public async Task OperationIsBoundToActorAndOriginalIntent()
	{
		var token = TestContext.Current.CancellationToken;
		await using var left = this.CreateAccess();
		await using var right = this.CreateAccess();
		var first = new ReportRepository(left, ACTOR);
		var second = new ReportRepository(right, "alice");
		var state = await first.SaveAsync(_workspace, REPORT, 0, new Source("regionalDaily.rptx"), token);
		var request = new Request(state, Guid.NewGuid());
		var original = await Publisher(first).PublishAsync(request, token);
		Assert.True(original.Succeeded, original.Code);
		Assert.NotNull(original.Receipt);
		Assert.Null(await second.FindAsync(request, token));

		// 未指定审核摘要与指定相同摘要仍是两个不同的意图。
		var altered = new Request(state, request.OperationId, original.Receipt.DependencyDigest);
		await ConflictAsync("ReportOperationConflict", () => first.FindAsync(altered, token).AsTask());
		var rejected = await Publisher(first).PublishAsync(altered, token);
		Assert.Equal(Status.Failed, rejected.Status);
		Assert.Equal("ReportOperationConflict", rejected.Code);

		var old = await first.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(old);
		await using var opened = await old.OpenAsync(token);
		var draft = await second.GetDraftAsync(_workspace, REPORT, token);
		Assert.NotNull(draft);
		var next = new Request(draft.State, request.OperationId, original.Receipt.DependencyDigest);
		var published = await Publisher(second).PublishAsync(next, token);
		Assert.True(published.Succeeded, published.Code);
		Assert.NotNull(published.Receipt);
		Assert.Equal(2, published.Receipt.PublicationVersion);
		Assert.Equal(original.Receipt.DependencyDigest, published.Receipt.DependencyDigest);
		await ConflictAsync("ReportPublicationChanged", () => old.OpenAsync(token).AsTask());
		using var buffer = new MemoryStream();
		await opened.CopyToAsync(buffer, token);
		Assert.Equal(await ReadAsync(draft, token), buffer.ToArray());
		await ConflictAsync("ReportOperationConflict", () => first.FindAsync(next, token).AsTask());

		// 同一稿件已被另一主体再次发布，重放首个请求仍应取回首个决议。
		await using var fresh = this.CreateAccess();
		var replay = await Publisher(new ReportRepository(fresh, ACTOR)).PublishAsync(request, token);
		Assert.NotNull(replay.Receipt);
		Assert.Equal(1, replay.Receipt.PublicationVersion);
		Assert.Equal(original.Receipt.PublishedTime, replay.Receipt.PublishedTime);
		var receipt = await second.FindAsync(next, token);
		Assert.NotNull(receipt);
		Assert.True(receipt.Matches(next));
		Assert.Equal(2, receipt.PublicationVersion);
		await VerifyAuditAsync(first, ACTOR, original.Receipt, token);
		await VerifyAuditAsync(first, "alice", receipt, token);
		await this.VerifyRowsAsync(2, 1, token);
	}
	#endregion

	#region 辅助方法
	private static async Task VerifyAuditAsync(IReportAuditRepository audits, string actor, Receipt receipt, CancellationToken cancellation)
	{
		var entry = await audits.GetAsync(receipt.WorkspaceId, receipt.ReportId, receipt.PublicationVersion, cancellation);
		Assert.NotNull(entry);
		Assert.Equal(receipt.WorkspaceId, entry.WorkspaceId);
		Assert.Equal(receipt.ReportId, entry.ReportId);
		Assert.Equal(receipt.PublicationVersion, entry.PublicationVersion);
		Assert.Equal(actor, entry.ActorId);
		Assert.Equal(receipt.OperationId, entry.OperationId);
		Assert.Equal(receipt.PublishedTime, entry.PublishedTime);
		Assert.Equal(TimeSpan.Zero, entry.PublishedTime.Offset);
	}

	private async Task VerifyRowsAsync(int versions, int dependencies, CancellationToken cancellation)
	{
		await using var connection = this.Connect();
		await connection.OpenAsync(cancellation);
		await using var command = connection.CreateCommand();
		command.CommandText = """
			SELECT (SELECT COUNT(*) FROM Reporting_Report),
			       (SELECT COUNT(*) FROM Reporting_ReportPublication),
			       (SELECT COUNT(*) FROM Reporting_ReportDependency),
			       (SELECT COUNT(*) FROM Reporting_ReportDependencyUse),
			       (SELECT COUNT(*) FROM Reporting_ReportReceipt),
			       (SELECT COUNT(*) FROM Reporting_ReportAudit),
			       (SELECT COUNT(*) FROM Reporting_ReportReceipt JOIN Reporting_ReportAudit
			        USING (WorkspaceId, ReportId, ActorId, OperationId, PublicationVersion, PublishedTime)),
			       (SELECT PublicationVersion FROM Reporting_ReportPublication);
			PRAGMA foreign_key_check;
			""";
		await using var reader = await command.ExecuteReaderAsync(cancellation);
		Assert.True(await reader.ReadAsync(cancellation));
		Assert.Equal(1, reader.GetInt32(0));
		Assert.Equal(1, reader.GetInt32(1));
		Assert.Equal(dependencies, reader.GetInt32(2));
		Assert.Equal(dependencies, reader.GetInt32(3));

		for(int i = 4; i < 8; i++)
			Assert.Equal(versions, reader.GetInt32(i));

		Assert.True(await reader.NextResultAsync(cancellation));
		Assert.False(await reader.ReadAsync(cancellation));
	}
	#endregion
}
