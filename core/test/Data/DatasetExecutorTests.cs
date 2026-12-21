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

namespace Zongsoft.Reporting.Tests.Data;

public class DatasetExecutorTests
{
	#region 静态变量
	private static readonly ResultSchema _schema = new([new("id", "Id", FieldType.Int64, false, FieldRole.Detail)]);
	private static readonly RecordBatch _one = new(_schema, [[1L]]);
	#endregion

	#region 读取和确认
	[Fact]
	public async Task CountsEmptyBatchesAndClosesBeforeSealing()
	{
		var closed = false;
		var reader = new Source([_one, new(_schema, []), _one], 2, () => closed = true);
		var writer = new Writer(2, 3, () => Assert.True(closed));
		await ExecuteAsync(reader, writer, TestContext.Current.CancellationToken);
		Assert.True(reader.TryGetCompletion(out var end));
		Assert.Same(end, writer.Completion);
		Assert.Equal(3, end.BatchCount);
		Assert.Equal(2, end.RowCount);
		Assert.Equal("v1", end.Version);
		Assert.Equal(1, reader.Disposals);
		Assert.Equal(1, writer.Disposals);
		Assert.Equal(1, writer.Seals);
	}

	[Fact]
	public async Task EnforcesTotalsAndRequiresAnExplicitEndAndAStructuredBatch()
	{
		var token = TestContext.Current.CancellationToken;
		await RejectAsync(new([_one, _one], 2), new(1), token);
		await RejectAsync(new([_one, new(_schema, [])], 1), new(2, 1), token);
		await RejectAsync(new([_one], 0), new(), token);
		await RejectAsync(new([], 0), new(), token);
		await RejectAsync(new([_one], 1) { MissingEnd = true }, new(), token);
		var changed = new ResultSchema([new("other", "Id", FieldType.Int64, false, FieldRole.Detail)]);
		await RejectAsync(new([new(changed, [[1L]])], 1), new(), token);
		await RejectAsync(new([], 0, schema: changed), new(), token);
	}

	[Fact]
	public async Task RejectsUnrelatedCompletionCountsAndClosedWriters()
	{
		var token = TestContext.Current.CancellationToken;

		foreach(var end in new DatasetReader.Completion[] { new(0, 1, new()), new(1, 2, new()), new(1, 1, new(0)) })
		{
			await using var writer = new Writer();
			await writer.AppendAsync(_one, token);
			await Assert.ThrowsAsync<InvalidDataException>(() => writer.SealAsync(end, token).AsTask());
			Assert.Equal(0, writer.Seals);
			await Assert.ThrowsAsync<InvalidOperationException>(() => writer.AppendAsync(_one, token).AsTask());
		}
	}

	[Fact]
	public async Task CancellationStopsEnumerationEvenWhenIgnoredBySource()
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var source = new Source([_one, _one], 2) { OnNext = stop.Cancel };
		var writer = new Writer();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExecuteAsync(source, writer, stop.Token));
		Assert.Equal(0, writer.BatchCount);
		Assert.Equal(1, source.Disposals);
		Assert.Equal(1, writer.Disposals);
		Assert.False(source.TryGetCompletion(out _));
	}

	[Fact]
	public async Task ConcurrentCloseWaitsForAnOutstandingReadAndSuppressesCompletion()
	{
		var token = TestContext.Current.CancellationToken;
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var source = new Source([_one], 1) { Gate = gate.Task };
		var iterator = source.ReadAsync(token).GetAsyncEnumerator(token);
		var moving = iterator.MoveNextAsync().AsTask();
		var closing = source.DisposeAsync().AsTask();

		try
		{
			Assert.False(closing.IsCompleted);
			Assert.Same(closing, iterator.DisposeAsync().AsTask());
			Assert.Equal(0, source.Disposals);
		}
		finally
		{
			gate.TrySetResult();
		}

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => moving.WaitAsync(token));
		await closing.WaitAsync(token);
		Assert.Equal(1, source.Disposals);
		Assert.False(source.TryGetCompletion(out _));
	}

	[Fact]
	public async Task AbandonmentCannotPublishCompletionOrRestartAReader()
	{
		var token = TestContext.Current.CancellationToken;
		await using var source = new Source([_one], 1);
		var batches = source.ReadAsync(token);
		await using var iterator = batches.GetAsyncEnumerator(token);
		Assert.True(await iterator.MoveNextAsync());
		Assert.Throws<InvalidOperationException>(() => batches.GetAsyncEnumerator(token));
		await iterator.DisposeAsync();
		Assert.False(source.TryGetCompletion(out _));
		Assert.Equal(1, source.Disposals);
	}

	[Fact]
	public async Task OpeningAndCleanupFailuresNeverSeal()
	{
		var token = TestContext.Current.CancellationToken;
		var writer = new Writer();
		await Assert.ThrowsAsync<IOException>(() => DatasetExecutor.ExecuteAsync(_ => throw new IOException(), writer, token).AsTask());
		Assert.Equal(1, writer.Disposals);
		var reader = new Source([_one], 1, () => throw new IOException("close"));
		writer = new Writer();
		await Assert.ThrowsAsync<IOException>(() => ExecuteAsync(reader, writer, token));
		Assert.False(reader.TryGetCompletion(out _));
		Assert.Equal(0, writer.Seals);
		Assert.Equal(1, reader.Disposals);
		Assert.Equal(1, writer.Disposals);

		reader = new Source([_one], 1, () => throw new IOException("close")) { MissingEnd = true };
		var failure = await Assert.ThrowsAsync<InvalidDataException>(() => ExecuteAsync(reader, new(), token));
		Assert.IsType<IOException>(failure.Data["Reader.Dispose"]);
	}
	#endregion

	#region 辅助方法
	private static Task ExecuteAsync(Source source, Writer writer, CancellationToken cancellation) =>
		DatasetExecutor.ExecuteAsync(_ => ValueTask.FromResult<DatasetReader>(source), writer, cancellation).AsTask();

	private static async Task RejectAsync(Source source, Writer writer, CancellationToken cancellation)
	{
		await Assert.ThrowsAsync<InvalidDataException>(() => ExecuteAsync(source, writer, cancellation));
		Assert.Equal(0, writer.Seals);
		Assert.Equal(1, source.Disposals);
		Assert.Equal(1, writer.Disposals);
	}
	#endregion

	#region 嵌套类型
	private sealed class Source(RecordBatch[] batches, long rows, Action? close = null, ResultSchema? schema = null) : DatasetReader(schema ?? _schema)
	{
		private int _index;
		public int Disposals { get; private set; }
		public bool MissingEnd { get; init; }
		public Action? OnNext { get; init; }
		public Task? Gate { get; init; }

		protected override async ValueTask<Step> OnReadAsync(CancellationToken cancellation)
		{
			if(this.Gate != null)
				await this.Gate;

			this.OnNext?.Invoke();
			return _index < batches.Length ? Step.Next(batches[_index++]) : this.MissingEnd ? default : Step.End(rows, "v1");
		}

		protected override ValueTask OnDisposeAsync()
		{
			this.Disposals++;
			close?.Invoke();
			return default;
		}
	}

	private sealed class Writer(long rows = 10, long batches = 10, Action? seal = null) :
		DatasetExecutor.Writer("data", _schema, new(1024), rows, batches)
	{
		public int Seals { get; private set; }
		public int Disposals { get; private set; }

		protected override ValueTask OnAppendAsync(RecordBatch batch, CancellationToken cancellation) => default;

		protected override ValueTask OnSealAsync(CancellationToken cancellation)
		{
			this.Seals++;
			seal?.Invoke();
			return default;
		}

		protected override ValueTask OnDisposeAsync()
		{
			this.Disposals++;
			return default;
		}
	}
	#endregion
}
