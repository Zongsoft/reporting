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

using Zongsoft.Common;
using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Tests.Definitions;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Tests.Catalogs;

public class MemoryReportRepositoryTests
{
	#region 测试数据
	private const string REPORT = "sales-daily";
	private readonly Guid _workspace = Guid.NewGuid();
	private readonly MemoryReportRepository _repository = new();

	private static byte[] Example(string extension = "rptj") =>
		Encoding.UTF8.GetBytes(DefinitionFileTests.Example("snapshotView." + extension));
	#endregion

	#region 操作者
	[Fact]
	public void ActorIdentifiersMustRoundTripWithoutCharacterReplacement()
	{
		Assert.Equal(IReportRepository.Capabilities.None, _repository.ForActor("user-\U0001F600").Features);
		Assert.Throws<ArgumentException>(() => _repository.ForActor("user-\ud800"));
		Assert.Throws<ArgumentException>(() => _repository.ForActor("user-\udc00"));
		Assert.Throws<ArgumentException>(() => _repository.ForActor("user\0name"));
		Assert.Throws<ArgumentException>(() => _repository.ForActor(" user"));
		Assert.Throws<ArgumentException>(() => _repository.ForActor(new string('a', 129)));
	}
	#endregion

	#region 草稿
	[Fact]
	public async Task StoresExactBytesUnderTheDestinationIdentityAndRechecksOldDescriptors()
	{
		var token = TestContext.Current.CancellationToken;
		Assert.Null(await _repository.GetDraftAsync(_workspace, REPORT, token));
		Assert.Null(await _repository.GetPublicationAsync(_workspace, REPORT, token));
		var bytes = Example();
		var source = new Source(bytes);
		var first = await _repository.SaveAsync(_workspace, REPORT, 0, source, token);
		Assert.Equal((_workspace, REPORT, 1L, 0), (first.WorkspaceId, first.ReportId, first.DraftVersion, first.PublicationVersion));
		Assert.Equal(Checksum.Compute("SHA256", bytes), first.DraftDigest);
		Assert.Equal(1, source.Opens);
		Array.Clear(bytes);
		Assert.Null(await _repository.GetDraftAsync(Guid.NewGuid(), REPORT, token));
		Assert.Null(await _repository.GetDraftAsync(_workspace, REPORT.ToUpperInvariant(), token));

		var draft = await _repository.GetDraftAsync(_workspace, REPORT, token);
		Assert.NotNull(draft);
		Assert.Equal(first, draft.State);
		Assert.Equal((REPORT, REPORT, "rptj"), (draft.Key, draft.Name, draft.Type));
		Assert.Null(draft.Url);
		await using var opened = await draft.OpenAsync(token);
		Assert.False(opened.CanWrite);
		Assert.True((await ReportDefinitionReader.ReadAsync(draft, token)).Succeeded);
		Assert.Equal(0, opened.Position);

		var copy = await _repository.SaveAsync(_workspace, "copy", 0, draft, token);
		Assert.Equal("copy", copy.ReportId);
		Assert.Equal(first.DraftDigest, copy.DraftDigest);
		var next = await _repository.SaveAsync(_workspace, REPORT, 1, draft, token);
		Assert.Equal(2, next.DraftVersion);
		Assert.Equal(first.DraftDigest, next.DraftDigest);
		await ConflictAsync("ReportDraftChanged", () => draft.OpenAsync(token).AsTask());
		await ConflictAsync("ReportDraftChanged", () => _repository.SaveAsync(_workspace, REPORT, 0, source, token).AsTask());
		Assert.Equal(1, source.Opens);
		Assert.True((await ReportDefinitionReader.ReadAsync(opened, token)).Succeeded);
	}

	[Fact]
	public async Task SavesAtTheLimitAndRejectsOneMoreByteWithoutReplacingTheDraft()
	{
		var token = TestContext.Current.CancellationToken;
		var bytes = new byte[DefinitionContract.MAXIMUM_BYTES];
		Array.Fill(bytes, (byte)' ');
		Example().CopyTo(bytes, 0);
		var state = await _repository.SaveAsync(_workspace, REPORT, 0, new Source(bytes), token);
		Assert.Equal(Checksum.Compute("SHA256", bytes), state.DraftDigest);

		foreach(var invalid in new byte[][] { [], "invalid"u8.ToArray(), "{\"version\":\"0.1\"}"u8.ToArray(), [.. bytes, 32] })
		{
			var stream = new MemoryStream(invalid, false);
			var source = new Source(_ => ValueTask.FromResult<Stream>(stream));
			await Assert.ThrowsAsync<InvalidDataException>(() => _repository.SaveAsync(_workspace, REPORT, 1, source, token).AsTask());
			Assert.False(stream.CanRead);
		}

		Assert.Equal(state, (await _repository.GetDraftAsync(_workspace, REPORT, token))!.State);
	}

	[Fact]
	public async Task AWriterPausedDuringReadCannotOverwriteAnotherWriter()
	{
		var token = TestContext.Current.CancellationToken;
		var first = await _repository.SaveAsync(_workspace, REPORT, 0, new Source(Example()), token);
		var ready = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
		var delayed = new Source(async cancellation => await ready.Task.WaitAsync(cancellation));
		var pending = _repository.SaveAsync(_workspace, REPORT, 1, delayed, token).AsTask();
		Assert.Equal(1, delayed.Opens);
		Assert.False(pending.IsCompleted);
		var winner = await _repository.SaveAsync(_workspace, REPORT, 1, new Source(Example("rptx")), token);
		ready.SetResult(new MemoryStream(Example(), false));
		await ConflictAsync("ReportDraftChanged", () => pending);
		Assert.Equal(first.DraftVersion + 1, winner.DraftVersion);
		Assert.Equal(winner, (await _repository.GetDraftAsync(_workspace, REPORT, token))!.State);
	}
	#endregion

	#region 单稿发布
	[Fact]
	public async Task SavingAndPublishingUseDifferentConditionsAndOnlyTheCurrentPublicationCanOpen()
	{
		var token = TestContext.Current.CancellationToken;
		var publisher = new ReportPublisher(_repository);
		var state = await _repository.SaveAsync(_workspace, REPORT, 0, new Source(Example()), token);
		var draft = await _repository.GetDraftAsync(_workspace, REPORT, token);
		Assert.NotNull(draft);
		var first = new Request(state, Guid.NewGuid());
		var change = await Change.PrepareAsync(publisher, first, token);
		var ready = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
		var delayed = new Source(async cancellation => await ready.Task.WaitAsync(cancellation));
		var saving = _repository.SaveAsync(_workspace, REPORT, 1, delayed, token).AsTask();
		var receipt = await _repository.CommitAsync(change, token);
		Assert.Equal(1, receipt.PublicationVersion);
		Assert.True((await ReportDefinitionReader.ReadAsync(draft, token)).Succeeded);
		var previous = await _repository.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(previous);
		var verifier = (IReportRepository.IPublicationVerifier)_repository;
		Assert.True(await verifier.IsCurrentAsync(previous.Manifest, "rptj", token));
		await Assert.ThrowsAsync<InvalidDataException>(() => verifier.IsCurrentAsync(previous.Manifest, "rptx", token).AsTask());

		ready.SetResult(new MemoryStream(Example("rptx"), false));
		var next = await saving;
		Assert.Equal((2L, 1), (next.DraftVersion, next.PublicationVersion));
		await ConflictAsync("ReportDraftChanged", () => draft.OpenAsync(token).AsTask());
		await using var previousStream = await previous.OpenAsync(token);
		var result = await publisher.PublishAsync(new Request(next, Guid.NewGuid()), token);
		Assert.True(result.Succeeded, result.Code);
		Assert.Equal(Status.Committed, result.Status);
		Assert.Equal(2, result.Receipt!.PublicationVersion);
		Assert.False(await verifier.IsCurrentAsync(previous.Manifest, previous.Type, token));
		await ConflictAsync("ReportPublicationChanged", () => previous.OpenAsync(token).AsTask());
		Assert.Same(ReportDefinitionFormat.Json, (await ReportDefinitionReader.ReadAsync(previousStream, token)).Format);
		var current = await _repository.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(current);
		Assert.Equal("rptx", current.Type);
		Assert.Equal(next.DraftDigest, current.Manifest.DefinitionDigest);
		Assert.Same(ReportDefinitionFormat.Xml, (await ReportDefinitionReader.ReadAsync(current, token)).Format);

		// 已提交意图先于草稿和发布计数核实。旧回执不提供打开旧发布稿的能力。
		Assert.Same(receipt, await _repository.FindAsync(first, token));
		Assert.Same(receipt, await _repository.CommitAsync(change, token));
		var altered = new Request(first.Expected, first.OperationId, receipt.DependencyDigest);
		await ConflictAsync("ReportOperationConflict", () => _repository.FindAsync(altered, token).AsTask());
		Assert.Equal(2, (await _repository.GetPublicationAsync(_workspace, REPORT, token))!.Manifest.PublicationVersion);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ConcurrentCommitsReplayOneIntentAndRejectASecondOne(bool replay)
	{
		var token = TestContext.Current.CancellationToken;
		var publisher = new ReportPublisher(_repository);
		var state = await _repository.SaveAsync(_workspace, REPORT, 0, new Source(Example()), token);
		var first = new Request(state, Guid.NewGuid());
		var second = new Request(state, replay ? first.OperationId : Guid.NewGuid());
		var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var left = CommitAsync(await Change.PrepareAsync(publisher, first, token));
		var right = CommitAsync(await Change.PrepareAsync(publisher, second, token));
		start.SetResult();
		var receipts = await Task.WhenAll(left, right);

		if(replay)
		{
			Assert.NotNull(receipts[0]);
			Assert.Same(receipts[0], receipts[1]);
		}
		else
			Assert.Single(receipts, item => item != null);

		Assert.Equal(1, (await _repository.GetPublicationAsync(_workspace, REPORT, token))!.Manifest.PublicationVersion);

		async Task<Receipt?> CommitAsync(Change change)
		{
			await start.Task.WaitAsync(token);

			try
			{
				return await _repository.CommitAsync(change, token);
			}
			catch(OperationException error) when(error.Reason == "ReportPublicationChanged")
			{
				return null;
			}
		}
	}

	[Fact]
	public async Task BindsChangesToTheirRepositoryAndSeparatesReceiptsByActorWithoutEviction()
	{
		var token = TestContext.Current.CancellationToken;
		var catalog = new MemoryReportRepository(maxReceipts: 2);
		var alice = catalog.ForActor("Alice");
		var other = catalog.ForActor("alice");
		var state = await alice.SaveAsync(_workspace, REPORT, 0, new Source(Example()), token);
		var first = new Request(state, Guid.NewGuid());
		var change = await Change.PrepareAsync(new ReportPublisher(alice), first, token);
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => other.CommitAsync(change, token).AsTask());
		Assert.Null(await catalog.GetPublicationAsync(_workspace, REPORT, token));
		var receipt = await alice.CommitAsync(change, token);
		var previous = await alice.GetPublicationAsync(_workspace, REPORT, token);
		Assert.NotNull(previous);
		Assert.Same(receipt, await catalog.ForActor("Alice").FindAsync(first, token));
		Assert.Null(await other.FindAsync(first, token));
		Assert.Null(await catalog.FindAsync(first, token));

		var next = (await other.GetDraftAsync(_workspace, REPORT, token))!.State;
		var second = new Request(next, first.OperationId);
		var publisher = new ReportPublisher(other);
		var another = await other.CommitAsync(await Change.PrepareAsync(publisher, second, token), token);
		Assert.Equal(2, another.PublicationVersion);
		Assert.Equal(previous.Manifest.DefinitionDigest, (await other.GetPublicationAsync(_workspace, REPORT, token))!.Manifest.DefinitionDigest);
		await ConflictAsync("ReportPublicationChanged", () => previous.OpenAsync(token).AsTask());
		await ConflictAsync("ReportOperationConflict", () => alice.FindAsync(second, token).AsTask());
		var current = (await other.GetDraftAsync(_workspace, REPORT, token))!.State;
		var last = new Request(current, Guid.NewGuid());
		var over = await Change.PrepareAsync(publisher, last, token);
		await ConflictAsync("ReportReceiptLimit", () => other.CommitAsync(over, token).AsTask());
		Assert.Null(await other.FindAsync(last, token));
		Assert.Same(receipt, await alice.FindAsync(first, token));
		Assert.Same(another, await other.FindAsync(second, token));
		Assert.Equal(current, (await catalog.GetDraftAsync(_workspace, REPORT, token))!.State);
	}
	#endregion

	#region 取消
	[Fact]
	public async Task CancellationAndResavingTheSameBytesInvalidatePendingWorkWithoutPublishing()
	{
		var token = TestContext.Current.CancellationToken;
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
		var source = new Source(Example());
		var first = await _repository.SaveAsync(_workspace, REPORT, 0, source, token);
		var request = new Request(first, Guid.NewGuid());
		var change = await Change.PrepareAsync(new ReportPublisher(_repository), request, token);
		var delayed = new Source(async _ =>
		{
			await stop.CancelAsync();
			return new MemoryStream(Example(), false);
		});

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _repository.SaveAsync(_workspace, REPORT, 1, delayed, stop.Token).AsTask());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _repository.CommitAsync(change, stop.Token).AsTask());
		var draft = await _repository.GetDraftAsync(_workspace, REPORT, token);
		Assert.NotNull(draft);
		Assert.Equal(first, draft.State);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => draft.OpenAsync(stop.Token).AsTask());
		var next = await _repository.SaveAsync(_workspace, REPORT, 1, source, token);
		Assert.Equal(first.DraftDigest, next.DraftDigest);
		await ConflictAsync("ReportDraftChanged", () => _repository.CommitAsync(change, token).AsTask());
		Assert.Null(await _repository.FindAsync(request, token));
		Assert.Null(await _repository.GetPublicationAsync(_workspace, REPORT, token));
	}
	#endregion

	#region 辅助方法
	private static async Task ConflictAsync(string reason, Func<Task> action) =>
		Assert.Equal(reason, (await Assert.ThrowsAsync<OperationException>(action)).Reason);

	private sealed class Source(Func<CancellationToken, ValueTask<Stream>> open) : ReportDescriptorBase("source", "source", "rptx")
	{
		internal Source(byte[] bytes) : this(_ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, false))) { }

		internal int Opens { get; private set; }

		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default)
		{
			this.Opens++;
			return open(cancellation);
		}
	}
	#endregion
}
