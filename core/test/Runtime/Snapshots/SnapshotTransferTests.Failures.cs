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
using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

partial class SnapshotTransferTests
{
	#region 读取失败
	[Fact]
	public async Task CancellationBetweenBatchesReleasesTheWorkspaceWithoutReopening()
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var batch = new RecordBatch(_schema, [["first"], ["next"]]);
		var body = await WriteAsync(new SnapshotWriter(store, new(CAPACITY)), batch, token);
		var budget = new DatasetExecutor.Budget(4096);
		var reader = new SnapshotReader(store, Restore(store, body), budget);
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
		await using var cursor = reader.Open("data", 1024, 1, stop.Token);
		Assert.True(await cursor.MoveNextAsync());
		var first = cursor.Current;
		await stop.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cursor.MoveNextAsync().AsTask());
		Assert.False(await cursor.MoveNextAsync());
		Assert.Equal("first", Assert.Single(first.Rows)[0]);
		Assert.Equal(1, store.Opens);
		Assert.Equal(1, store.Closes);
		AssertAvailable(budget, 4096);

		await using var cancelled = reader.Open("data", 1024, 1, stop.Token);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.MoveNextAsync().AsTask());
		Assert.Throws<KeyNotFoundException>(() => reader.Open("DATA", 1024, 1, token));
		Assert.Equal(1, store.Opens);
		AssertAvailable(budget, 4096);
	}

	[Fact]
	public async Task RejectsARowExceedingBatchMemoryDespiteHighCompression()
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var body = await WriteAsync(new SnapshotWriter(store, new(CAPACITY), _compression), Line(4096), token);
		Assert.Equal("br", Assert.Single(body.Parts).Compression);
		var budget = new DatasetExecutor.Budget(CAPACITY);
		var reader = new SnapshotReader(store, Restore(store, body), budget);
		await using var cursor = reader.Open("alias", 4096, 1, token);
		await Assert.ThrowsAsync<InvalidDataException>(() => cursor.MoveNextAsync().AsTask());
		Assert.Equal(1, store.Opens);
		Assert.Equal(1, store.Closes);
		AssertAvailable(budget, CAPACITY);
	}

	[Fact]
	public async Task RefusesTruncatedExtendedCorruptAndConcatenatedBlocks()
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var writer = new SnapshotWriter(store, new(CAPACITY), _compression);
		var body = await WriteAsync(writer, Line(4096), token);
		var original = Assert.Single(body.Parts);
		var bytes = Assert.Single(store.Items);
		var corrupt = bytes.ToArray();
		corrupt[0] ^= 1;

		await RejectAsync(original, bytes[..^1]);
		await RejectAsync(original, [.. bytes, 1, 2, 3]);
		await RejectAsync(original, corrupt);

		// 重新计算摘要，确保压缩器本身拒绝截断、尾随数据、拼接块和错误的原长。
		await RejectPackedAsync(bytes[..^1], original.RawLength);
		await RejectPackedAsync([.. bytes, 1], original.RawLength);
		await RejectPackedAsync([.. bytes, .. bytes], original.RawLength);
		await RejectPackedAsync(bytes, original.RawLength - 1);
		await RejectPackedAsync(bytes, original.RawLength + 1);

		Task RejectPackedAsync(byte[] data, int length) =>
			RejectAsync(new(0, 1, data.Length, length, "br", Common.Checksum.Compute("SHA256", data)), data);

		async Task RejectAsync(SnapshotManifest.Index.Part part, byte[] data)
		{
			store.Items[0] = data;
			var budget = new DatasetExecutor.Budget(WORKSPACE);
			var reader = new SnapshotReader(store, Restore(store, new(body.Codec, 1, [part])), budget);
			int start = store.BytesRead;
			int opens = store.Opens;
			await using var cursor = reader.Open("data", 32768, 10, token);
			var error = await Assert.ThrowsAsync<InvalidDataException>(() => cursor.MoveNextAsync().AsTask());
			Assert.Equal(0, error.Data["Part"]);
			Assert.False(await cursor.MoveNextAsync());
			Assert.Equal(opens + 1, store.Opens);
			Assert.Equal(store.Opens, store.Closes);
			Assert.Equal(Math.Min(data.Length, part.Length + 1), store.BytesRead - start);
			AssertAvailable(budget, WORKSPACE);
		}
	}

	[Fact]
	public async Task RejectsInvalidFinalRowBeforeReturningTheFirstBatch()
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var batch = new RecordBatch(_schema, [["first"], ["last"]]);
		var body = await WriteAsync(new SnapshotWriter(store, new(CAPACITY)), batch, token);
		var bytes = Assert.Single(store.Items);
		bytes[^1] = 0xff;
		var part = new SnapshotManifest.Index.Part(0, 2, bytes.Length, bytes.Length, null, Common.Checksum.Compute("SHA256", bytes));
		var reader = new SnapshotReader(store, Restore(store, new(body.Codec, 2, [part])), new(CAPACITY));
		await using var cursor = reader.Open("data", 1024, 1, token);
		var error = await Assert.ThrowsAsync<InvalidDataException>(() => cursor.MoveNextAsync().AsTask());
		Assert.IsType<System.Text.DecoderFallbackException>(error.InnerException);
		Assert.False(await cursor.MoveNextAsync());
		Assert.Equal(1, store.Closes);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ClosesBeforeDeliveryAndKeepsTheFirstFailure(bool failRead)
	{
		var token = TestContext.Current.CancellationToken;
		var read = new IOException("read");
		var close = new IOException("close");
		await using var store = new Store { Reading = failRead ? Task.FromException(read) : null, CloseError = close };
		var body = await WriteAsync(new SnapshotWriter(store, new(CAPACITY)), Line(18), token);
		var budget = new DatasetExecutor.Budget(CAPACITY);
		var reader = new SnapshotReader(store, Restore(store, body), budget);
		await using var cursor = reader.Open("data", 1024, 1, token);
		var error = await Assert.ThrowsAsync<IOException>(() => cursor.MoveNextAsync().AsTask());
		Assert.Same(failRead ? read : close, error);

		if(failRead)
			Assert.Same(close, error.Data["Dispose"]);

		Assert.Equal(1, store.Closes);
		AssertAvailable(budget, CAPACITY);
	}

	[Fact]
	public async Task ConcurrentCloseDrainsBorrowedMemoryAndRefusesOverlappingMoves()
	{
		var token = TestContext.Current.CancellationToken;
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		await using var store = new Store { Reading = gate.Task };
		var body = await WriteAsync(new SnapshotWriter(store, new(CAPACITY)), Line(18), token);
		int size = body.BufferSize + sizeof(int) + 1024;
		var budget = new DatasetExecutor.Budget(size);
		var reader = new SnapshotReader(store, Restore(store, body), budget);
		await using var cursor = reader.Open("data", 1024, 1, token);
		var moving = cursor.MoveNextAsync().AsTask();
		Assert.False(moving.IsCompleted);
		await Assert.ThrowsAsync<InvalidOperationException>(() => cursor.MoveNextAsync().AsTask());
		var first = cursor.DisposeAsync().AsTask();
		var second = cursor.DisposeAsync().AsTask();
		Assert.Same(first, second);
		Assert.False(first.IsCompleted);
		Assert.False(budget.TryReserve(1));
		Assert.Equal(0, store.Closes);
		gate.SetResult();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => moving);
		await first.WaitAsync(token);
		Assert.False(await cursor.MoveNextAsync());
		Assert.Equal(1, store.Closes);
		AssertAvailable(budget, size);
	}
	#endregion

	#region 写入失败
	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public async Task HoldsBothBuffersUntilThePhysicalWriteFinishes(bool cancel, bool fail)
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		await using var store = new Store { Writing = gate.Task };
		var budget = new DatasetExecutor.Budget(WORKSPACE);
		var writer = new SnapshotWriter(store, budget, _compression);
		await using var output = writer.CreateWriter(_schema);
		await output.AppendAsync(Line(CAPACITY), stop.Token);
		var completion = new DatasetReader.Completion(1, 1, new(1));
		var pending = output.SealAsync(completion, stop.Token).AsTask();

		if(cancel)
			await stop.CancelAsync();

		Assert.False(pending.IsCompleted);
		Assert.Empty(store.Items);
		Assert.False(budget.TryReserve(1));
		var closing = output.DisposeAsync().AsTask();
		Assert.False(closing.IsCompleted);
		Assert.Throws<InvalidOperationException>(() => writer.CreateWriter(_schema));

		if(fail)
			gate.SetException(new IOException("write"));
		else
			gate.SetResult();

		if(fail)
			await Assert.ThrowsAsync<IOException>(() => pending);
		else if(cancel)
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
		else
		{
			await pending;
			Assert.True(Assert.Single(output.Body!.Parts).Digest.Verify(Assert.Single(store.Items)));
		}

		await closing;

		Assert.Equal(1, store.Attempts);
		AssertAvailable(budget, WORKSPACE);
		await Assert.ThrowsAsync<InvalidOperationException>(() => output.SealAsync(completion, TestContext.Current.CancellationToken).AsTask());

		if(fail || cancel)
			Assert.Throws<InvalidOperationException>(() => writer.CreateWriter(_schema));
	}

	[Fact]
	public async Task AppliesRawAndStoredLimitsIndependentlyAndNeverRetries()
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var budget = new DatasetExecutor.Budget(CAPACITY);
		var raw = new SnapshotWriter(store, budget, _compression, rawLimit: 4095);
		await Assert.ThrowsAsync<InvalidDataException>(() => WriteAsync(raw, Line(4096), token).AsTask());

		var fallback = new SnapshotWriter(store, budget, _compression, storedLimit: CAPACITY * 7 / 8);
		await Assert.ThrowsAsync<InvalidDataException>(() => WriteAsync(fallback, Line(CAPACITY), token).AsTask());

		var oversized = new SnapshotWriter(store, budget, _compression);
		await Assert.ThrowsAsync<InvalidDataException>(() => WriteAsync(oversized, Line(CAPACITY + 1), token).AsTask());

		var limited = new SnapshotWriter(store, new(CAPACITY - 1));
		await Assert.ThrowsAsync<InsufficientMemoryException>(() => WriteAsync(limited, Line(18), token).AsTask());
		Assert.Equal(0, store.Attempts);
		AssertAvailable(budget, CAPACITY);

		var packed = new SnapshotWriter(store, budget, _compression, storedLimit: 1024);
		var body = await WriteAsync(packed, Line(4096), token);
		Assert.Equal("br", Assert.Single(body.Parts).Compression);
		await Assert.ThrowsAsync<InvalidDataException>(() => WriteAsync(packed, Line(1024), token).AsTask());
		Assert.Throws<InvalidOperationException>(() => packed.CreateWriter(_schema));
		Assert.Equal(1, store.Attempts);
		AssertAvailable(budget, CAPACITY);
	}

	[Fact]
	public async Task CancellationBeforeStorageAndAbandonedBodiesInvalidateTheCandidate()
	{
		await using var store = new Store();
		var budget = new DatasetExecutor.Budget(CAPACITY);
		var writer = new SnapshotWriter(store, budget);
		await using var output = writer.CreateWriter(_schema);
		await output.AppendAsync(Line(64), TestContext.Current.CancellationToken);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => output.SealAsync(new(1, 1, new()), new CancellationToken(true)).AsTask());
		await output.DisposeAsync();
		Assert.Throws<InvalidOperationException>(() => writer.CreateWriter(_schema));
		AssertAvailable(budget, CAPACITY);

		writer = new SnapshotWriter(store, budget);

		await using(var other = writer.CreateWriter(_schema))
			await other.AppendAsync(Line(64), TestContext.Current.CancellationToken);

		Assert.Throws<InvalidOperationException>(() => writer.CreateWriter(_schema));
		Assert.Equal(0, store.Attempts);
		AssertAvailable(budget, CAPACITY);
	}
	#endregion
}
