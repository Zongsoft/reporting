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
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime.Snapshots;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

partial class SnapshotTransferTests
{
	#region 执行与交付
	[Fact]
	public async Task RestoresExecutionBytesWithoutTheOriginalExecutionOrItsInputs()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new Store();
		var input = new ReportExecutor.Input([ReportExecutor.Input.Slot.From("rows", Line(4096))]) { Compression = _compression };
		var result = await ReportExecutor.ExecuteAsync(Report(), input, store, store.Key, "sales", 7, token);
		Assert.Equal(1, store.Seals);
		Assert.Equal(1, store.Disposals);
		var bytes = result.Content.ToArray();
		await result.DisposeAsync();
		var entry = SnapshotManifest.Entry.Restore(store.Key, "sales", 7, DateTimeOffset.MaxValue, bytes);
		Assert.Equal(2, entry.Manifest.Results.Length);
		Assert.Single(entry.Storage.Bodies);
		var part = Assert.Single(entry.Storage.Bodies[0].Parts);
		Assert.Equal("br", part.Compression);
		var reader = new SnapshotReader(store, entry.Storage, new(CAPACITY));
		await using var cursor = reader.Open("copy", 32768, 1, token);
		Assert.True(await cursor.MoveNextAsync());
		Assert.Equal(Line(4096).Rows[0][0], Assert.Single(cursor.Current.Rows)[0]);
		Assert.False(await cursor.MoveNextAsync());
	}

	[Theory]
	[InlineData(true, true)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public async Task PhysicalSealAndCloseMustSucceedBeforeHandoff(bool failSeal, bool failClose)
	{
		var token = TestContext.Current.CancellationToken;
		var store = new Store
		{
			SealError = failSeal ? new IOException("seal") : null,
			DisposeError = failClose ? new IOException("dispose") : null,
		};
		var input = new ReportExecutor.Input([ReportExecutor.Input.Slot.From("rows", Line(18))]);
		var failure = await Assert.ThrowsAsync<IOException>(() =>
			ReportExecutor.ExecuteAsync(Report(), input, store, store.Key, "sales", 7, token).AsTask());
		Assert.Same(store.SealError ?? store.DisposeError, failure);
		Assert.Equal(1, store.Attempts);
		Assert.Equal(1, store.Seals);
		Assert.Equal(1, store.Disposals);
	}

	[Fact]
	public async Task RejectsWrongSourceTotalsEvenAfterACompletePartWasWritten()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new Store();
		var source = new[] { Line(CAPACITY), Line(18) }.ToAsyncEnumerable();
		var input = new ReportExecutor.Input([new("rows", _schema, _ => ValueTask.FromResult(DatasetReader.Create(_schema, source, new(3))))]);
		await Assert.ThrowsAsync<InvalidDataException>(() =>
			ReportExecutor.ExecuteAsync(Report(), input, store, store.Key, "sales", 7, token).AsTask());
		Assert.Equal(1, store.Attempts);
		Assert.Equal(0, store.Seals);
		Assert.Equal(1, store.Disposals);
	}

	[Theory]
	[InlineData(1, false)]
	[InlineData(2, true)]
	public async Task BindsSharedQueryParametersAndChargesEachPhysicalSource(long limit, bool succeeds)
	{
		var token = TestContext.Current.CancellationToken;
		var store = new Store();
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("count", "Count", FieldType.Int64, false, false, 1L));
		builder.Datasets.Add(new("first", new DatasetBinding.Shared("shared/data", 1, [new("size", "count")]), _schema));
		builder.Datasets.Add(new("second", new DatasetBinding.Shared("shared/data", 1, [new("size", "count")]), _schema));
		var definition = builder.Build();
		int opened = 0;
		var input = new ReportExecutor.Input
		{
			Limits = new() { MaxTotalRows = limit },
			Query = (dataset, parameters, cancellation) =>
			{
				Assert.True(parameters.TryGetValue("count", out var size));
				Assert.Equal(1L, size);
				Assert.Equal(opened++ == 0 ? "first" : "second", dataset.Name);
				return ValueTask.FromResult(DatasetReader.Create(dataset.Schema, new[] { Line(18) }.ToAsyncEnumerable()));
			},
		};

		if(succeeds)
		{
			await using var result = await ReportExecutor.ExecuteAsync(definition, input, store, store.Key, "sales", 7, token);
			Assert.Equal(2, result.Results.Length);
			Assert.Equal(1, store.Seals);
		}
		else
		{
			await Assert.ThrowsAsync<InvalidDataException>(() =>
				ReportExecutor.ExecuteAsync(definition, input, store, store.Key, "sales", 7, token).AsTask());
			Assert.Equal(0, store.Seals);
		}

		Assert.Equal(2, opened);
		Assert.Equal(1, store.Disposals);
	}

	[Fact]
	public async Task RefusesSnapshotsThatCannotBeReadWithinTheSameLimits()
	{
		var token = TestContext.Current.CancellationToken;
		var slot = ReportExecutor.Input.Slot.From("rows", Line(18));
		int size = 128 + 64 + IntPtr.Size + 32 + 2;
		var store = new Store();
		var small = new ReportExecutor.Input([slot]) { Limits = new() { BatchBytes = size - 1 } };
		await Assert.ThrowsAsync<InvalidDataException>(() => ReportExecutor.ExecuteAsync(Report(), small, store, store.Key, "sales", 1, token).AsTask());
		Assert.Equal(0, store.Attempts);
		Assert.Equal(0, store.Seals);

		store = new Store();
		int limit = CAPACITY - (18 + 1 + sizeof(int));
		var insufficient = new ReportExecutor.Input([slot]) { Limits = new() { WorkingBytes = CAPACITY, BatchBytes = limit + 1 } };
		await Assert.ThrowsAsync<InsufficientMemoryException>(() =>
			ReportExecutor.ExecuteAsync(Report(), insufficient, store, store.Key, "sales", 1, token).AsTask());
		Assert.Equal(1, store.Attempts);
		Assert.Equal(0, store.Seals);

		foreach(int batchLimit in new[] { size, limit })
		{
			store = new Store();
			var exact = new ReportExecutor.Input([slot]) { Limits = new() { WorkingBytes = CAPACITY, BatchBytes = batchLimit } };
			await using var result = await ReportExecutor.ExecuteAsync(Report(), exact, store, store.Key, "sales", 1, token);
			Assert.Single((await result.ReadAsync("data", token).SingleAsync(token)).Rows);
		}
	}

	[Fact]
	public async Task EnforcesRetainedMemoryAndDoesNotChargeForAliases()
	{
		var token = TestContext.Current.CancellationToken;
		var slot = ReportExecutor.Input.Slot.From("rows", Line(18));
		int size = 128 + 64 + IntPtr.Size + 32 + 2;
		var limited = new ReportExecutor.Input([slot]) { Limits = new() { RetainedBytes = size - 1 } };
		await Assert.ThrowsAsync<InsufficientMemoryException>(() => ReportExecutor.ExecuteAsync(Report(), limited, token).AsTask());
		var exact = new ReportExecutor.Input([slot]) { Limits = new() { RetainedBytes = size } };
		await using var result = await ReportExecutor.ExecuteAsync(Report(), exact, token);
		var first = await result.ReadAsync("data", token).SingleAsync(token);
		Assert.Same(first, await result.ReadAsync("copy", token).SingleAsync(token));
	}
	#endregion

	#region 辅助方法
	private static ReportDefinition Report()
	{
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("data", new DatasetBinding.Supplied("rows"), _schema));
		builder.Datasets.Add(new("copy", new DatasetBinding.Supplied("rows"), _schema));
		return builder.Build();
	}
	#endregion
}
