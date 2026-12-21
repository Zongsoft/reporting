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
using System.Runtime.CompilerServices;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Runtime;

partial class ReportExecutor
{
	private sealed class MemoryStore : IStorage
	{
		#region 私有变量
		private readonly Context _context;
		private readonly DatasetExecutor.Budget _retained;
		private readonly List<ImmutableArray<RecordBatch>> _bodies;
		#endregion

		#region 构造函数
		internal MemoryStore(Context context)
		{
			_context = context;
			_retained = new(context.Input.Limits.RetainedBytes);
			_bodies = new(context.BodyCount);
		}
		#endregion

		#region 存储方法
		public DatasetExecutor.Writer CreateWriter(int ordinal)
		{
			_context.CheckProducer(ordinal, _bodies.Count);
			var result = _context.Results[ordinal];
			return new Writer(this, result.Name, result.Schema, _context.Input.Limits);
		}

		public IAsyncEnumerable<RecordBatch> ReadAsync(int ordinal, CancellationToken cancellation = default) =>
			ReadAsync(_bodies[_context.Results[ordinal].Body], cancellation);

		internal Result Complete()
		{
			if(_bodies.Count != _context.BodyCount)
				throw new InvalidOperationException(Properties.Resources.Execution_Unavailable_Message);

			var rows = new long[_bodies.Count];

			for(int i = 0; i < rows.Length; i++)
				rows[i] = _bodies[i].Sum(batch => (long)batch.Rows.Length);

			var results = ImmutableArray.CreateBuilder<SnapshotResult>(_context.Results.Length);
			var bodies = new ImmutableArray<RecordBatch>[_context.Results.Length];

			foreach(var item in _context.Results)
			{
				bodies[results.Count] = _bodies[item.Body];
				results.Add(new SnapshotResult(item.Name, item.Schema, rows[item.Body]));
			}

			// 仅移交不可变批次，不保留输入工厂、参数和执行上下文。
			return new Result(results.MoveToImmutable(), (index, token) => ReadAsync(bodies[index], token));
		}

		private static async IAsyncEnumerable<RecordBatch> ReadAsync(ImmutableArray<RecordBatch> batches,
			[EnumeratorCancellation] CancellationToken cancellation)
		{
			foreach(var batch in batches)
			{
				cancellation.ThrowIfCancellationRequested();
				yield return batch;
			}

			await Task.CompletedTask;
		}
		#endregion

		#region 嵌套类型
		private sealed class Writer(MemoryStore store, string name, ResultSchema schema, Limits limits) :
			DatasetExecutor.Writer(name, schema, store._context.Budget, store._context.RowLimit, limits.MaxBatches)
		{
			private readonly ImmutableArray<RecordBatch>.Builder _batches = ImmutableArray.CreateBuilder<RecordBatch>();
			private long _reserved;

			protected override ValueTask OnAppendAsync(RecordBatch batch, CancellationToken cancellation)
			{
				long size = RecordBatch.OVERHEAD;

				foreach(var row in batch.Rows)
				{
					cancellation.ThrowIfCancellationRequested();
					size = checked(size + RecordBatch.Measure(row));
				}

				if(!store._retained.TryReserve(size))
					throw new InsufficientMemoryException(Properties.Resources.Execution_Memory_Message);

				_reserved += size;
				_batches.Add(batch);
				return default;
			}

			protected override ValueTask OnSealAsync(CancellationToken cancellation)
			{
				if(_batches.Count != this.BatchCount || _batches.Sum(batch => (long)batch.Rows.Length) != this.RowCount)
					throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);

				store._bodies.Add(_batches.DrainToImmutable());
				_reserved = 0;
				return default;
			}

			protected override ValueTask OnDisposeAsync()
			{
				_batches.Clear();
				store._retained.Release(_reserved);
				return default;
			}
		}
		#endregion
	}
}
