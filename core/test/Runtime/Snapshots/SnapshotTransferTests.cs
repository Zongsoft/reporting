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

using System.Collections.Immutable;

using Zongsoft.IO.Compression;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

public partial class SnapshotTransferTests
{
	#region 常量和变量
	private const int CAPACITY = SnapshotCodec.MAXIMUM_LENGTH;
	private const int WORKSPACE = CAPACITY + CAPACITY * 7 / 8;
	private static readonly ResultSchema _schema = new([new("text", "Text", FieldType.String, false, FieldRole.Detail)]);
	private static readonly Compressor.Options _compression = Compressor.Options.Parse("br:4096");
	#endregion

	#region 压缩选择
	[Theory]
	[InlineData(4095, 0, true, false)]
	[InlineData(4096, 0, false, false)]
	[InlineData(4096, 0, true, true)]
	[InlineData(139810, 0, true, true)]
	[InlineData(139811, 122333, true, false)]
	[InlineData(139811, 122334, true, true)]
	[InlineData(262144, 229376, true, true)]
	public async Task SelectsOneRepresentationAndUsesExactTrialSpace(int length, int extra, bool enabled, bool packed)
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var budget = new DatasetExecutor.Budget(CAPACITY + extra);
		var writer = new SnapshotWriter(store, budget, enabled ? _compression : default);
		var batch = Line(length);
		var body = await WriteAsync(writer, batch, token);
		var part = Assert.Single(body.Parts);
		var payload = Assert.Single(store.Items);
		Assert.Equal(packed ? "br" : null, part.Compression);
		Assert.Equal(length, part.RawLength);
		Assert.Equal(payload.Length, part.Length);
		Assert.True(part.Digest.Verify(payload));
		Assert.Equal(1, store.Attempts);
		AssertAvailable(budget, CAPACITY + extra);

		if(packed)
		{
			int limit = length * 7 / 8;
			Assert.InRange(part.Length, 1, limit);
			Assert.Equal(length + limit <= CAPACITY ? length : 0, store.Offset);
			Assert.Equal(length + limit <= CAPACITY ? CAPACITY : limit, store.Capacity);
		}
		else
		{
			Assert.Equal(length, part.Length);
			Assert.True(payload.AsSpan(0, 4).SequenceEqual("ZSB1"u8));
			Assert.Equal(0, store.Offset);
		}

		var reader = new SnapshotReader(store, Restore(store, body), new DatasetExecutor.Budget(2_000_000));
		await using var cursor = reader.Open("alias", 600_000, 1, token);
		Assert.True(await cursor.MoveNextAsync());
		Assert.Equal(batch.Rows[0][0], Assert.Single(cursor.Current.Rows)[0]);
		Assert.False(await cursor.MoveNextAsync());
		Assert.Equal(1, store.Opens);
		Assert.Equal(1, store.Closes);
		Assert.Equal(payload.Length, store.BytesRead);
	}

	[Fact]
	public async Task RejectsUnsupportedCompressionAndRetainsUnprofitableRawBytes()
	{
		await using var store = new Store();
		var budget = new DatasetExecutor.Budget(CAPACITY);

		foreach(var name in new[] { "other", "GZip", "Deflate", "ZLib" })
			Assert.Throws<ArgumentException>(() => new SnapshotWriter(store, budget, new(name, 0)));

		var token = TestContext.Current.CancellationToken;
		var writer = new SnapshotWriter(store, budget, new("bRoTlI", 0));
		var first = await WriteAsync(writer, Line(18), token);
		Assert.Null(Assert.Single(first.Parts).Compression);
		Assert.Equal(18, store.Items[0].Length);
		Assert.Equal((byte)'x', store.Items[0][^1]);

		var second = await WriteAsync(writer, Line(4096), token);
		Assert.Equal("br", Assert.Single(second.Parts).Compression);
		Assert.Equal(1, second.Parts[0].Number);
		Assert.Equal(2, store.Attempts);
	}
	#endregion

	#region 分片与分批
	[Fact]
	public async Task ReadsSharedMixedPartsWithIndependentCursors()
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var writer = new SnapshotWriter(store, new DatasetExecutor.Budget(CAPACITY), _compression);
		var output = writer.CreateWriter(_schema);
		var source = new[] { Repeat(31), Repeat(0), Repeat(4066) }.ToAsyncEnumerable();
		await DatasetExecutor.ExecuteAsync(_ => ValueTask.FromResult(DatasetReader.Create(_schema, source)), output, token);
		var body = output.Body!;
		Assert.Equal(3, output.Completion!.BatchCount);
		Assert.Equal(4097, body.Rows);
		Assert.Equal(2, body.Parts.Length);
		Assert.Equal(53260, body.Parts[0].RawLength);
		Assert.Equal("br", body.Parts[0].Compression);
		Assert.Equal(25, body.Parts[1].Length);
		Assert.Null(body.Parts[1].Compression);

		int size = body.BufferSize + body.MaximumRows * sizeof(int) + 32768;
		var budget = new DatasetExecutor.Budget(2 * size);
		var reader = new SnapshotReader(store, Restore(store, body), budget);
		await using var first = reader.Open("data", 32768, 64, token);
		await using var second = reader.Open("alias", 32768, 64, token);
		await using var third = reader.Open("alias", 32768, 64, token);
		Assert.Equal(0, store.Opens);

		Assert.True(await first.MoveNextAsync());
		Assert.True(await second.MoveNextAsync());
		Assert.Equal(2, store.Closes);
		Assert.False(budget.TryReserve(1));
		await Assert.ThrowsAsync<InsufficientMemoryException>(() => third.MoveNextAsync().AsTask());
		Assert.Equal(2, store.Opens);
		Assert.NotSame(first.Current, second.Current);
		await second.DisposeAsync();
		AssertAvailable(budget, size);

		int batches = 0, count = 0;

		do
		{
			count += first.Current.Rows.Length;
			batches++;
		}
		while(await first.MoveNextAsync());

		Assert.Equal(65, batches);
		Assert.Equal(4097, count);
		Assert.Equal(3, store.Opens);
		Assert.Equal(3, store.Closes);
		AssertAvailable(budget, 2 * size);

		static RecordBatch Repeat(int rows) => new(_schema, [.. Enumerable.Repeat<ImmutableArray<object?>>(["12345678"], rows)]);
	}

	[Fact]
	public async Task EmptyBodyUsesNoWorkspaceAndExactByteLimitDoesNotSplitARow()
	{
		var token = TestContext.Current.CancellationToken;
		await using var store = new Store();
		var empty = await WriteAsync(new SnapshotWriter(store, new(0)), new RecordBatch(_schema, []), token);
		Assert.Empty(empty.Parts);
		var reader = new SnapshotReader(store, Restore(store, empty), new(0));
		await using var cursor = reader.Open("data", 1024, 10, token);
		Assert.False(await cursor.MoveNextAsync());
		Assert.Equal(0, store.Opens);
		Assert.Equal(0, store.Attempts);

		var writer = new SnapshotWriter(store, new(CAPACITY));
		var body = await WriteAsync(writer, new RecordBatch(_schema, [Line(CAPACITY).Rows[0], ["y"]]), token);
		Assert.Equal(2, body.Parts.Length);
		Assert.Equal(CAPACITY, body.Parts[0].Length);
		Assert.Equal(18, body.Parts[1].Length);
		Assert.Equal(1, body.Parts[1].Rows);
	}
	#endregion

	#region 辅助方法
	private static RecordBatch Line(int length) => new(_schema, [[new string('x', length - SnapshotCodec.HEADER_SIZE - 5)]]);

	private static async ValueTask<SnapshotManifest.Index.Body> WriteAsync(SnapshotWriter writer, RecordBatch batch, CancellationToken cancellation)
	{
		var output = writer.CreateWriter(_schema);
		await DatasetExecutor.ExecuteAsync(_ => ValueTask.FromResult(DatasetReader.Create(_schema, new[] { batch }.ToAsyncEnumerable())), output, cancellation);
		return output.Body!;
	}

	private static SnapshotManifest.Index Restore(Store store, SnapshotManifest.Index.Body body)
	{
		var index = new SnapshotManifest.Index(store.Key, "stores", 3, [("data", 0), ("alias", 0)], [body]);
		return SnapshotManifest.Entry.Restore(store.Key, "stores", 3, DateTimeOffset.MaxValue, index.Encode()).Storage;
	}

	private static void AssertAvailable(DatasetExecutor.Budget budget, long size)
	{
		Assert.True(budget.TryReserve(size));
		Assert.False(budget.TryReserve(1));
		budget.Release(size);
	}
	#endregion
}
