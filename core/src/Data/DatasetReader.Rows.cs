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

namespace Zongsoft.Reporting.Data;

partial class DatasetReader
{
	#region 行工厂
	/// <summary>首次推进时获取同步序列，按声明顺序投影并组批。空序列交付一个带结构的空批次。</summary>
	public static DatasetReader FromRows<T>(ResultSchema schema, Limits limits, Func<CancellationToken, IEnumerable<T>> read,
		Func<T, ImmutableArray<object?>> project) => new RowReader<T>(schema, limits, Open(read), project, null);

	/// <summary>读取同步序列。全部批次交付且消费方继续推进时，调用一次终点信息委托。</summary>
	public static DatasetReader FromRows<T>(ResultSchema schema, Limits limits, Func<CancellationToken, IEnumerable<T>> read,
		Func<T, ImmutableArray<object?>> project, Func<EndInfo> getEndInfo) =>
		new RowReader<T>(schema, limits, Open(read), project, Check(getEndInfo));

	/// <summary>首次推进时获取异步序列，按声明顺序投影并组批。空序列交付一个带结构的空批次。</summary>
	public static DatasetReader FromAsyncRows<T>(ResultSchema schema, Limits limits, Func<CancellationToken, IAsyncEnumerable<T>> read,
		Func<T, ImmutableArray<object?>> project) => new RowReader<T>(schema, limits, Open(read), project, null);

	/// <summary>读取异步序列。全部批次交付且消费方继续推进时，调用一次终点信息委托。</summary>
	public static DatasetReader FromAsyncRows<T>(ResultSchema schema, Limits limits, Func<CancellationToken, IAsyncEnumerable<T>> read,
		Func<T, ImmutableArray<object?>> project, Func<EndInfo> getEndInfo) =>
		new RowReader<T>(schema, limits, Open(read), project, Check(getEndInfo));
	#endregion

	#region 私有方法
	internal static DatasetReader FromCalculation(ResultSchema schema, Limits limits, Func<CancellationToken, IAsyncEnumerable<ImmutableArray<object?>>> read,
		Func<EndInfo> getEndInfo, Func<long> getNextSize) =>
		new RowReader<ImmutableArray<object?>>(schema, limits, Open(read), static row => row, getEndInfo, getNextSize);

	private static T Check<T>(T callback, [CallerArgumentExpression(nameof(callback))] string? name = null) where T : Delegate
	{
		ArgumentNullException.ThrowIfNull(callback, name);
		return callback.HasSingleTarget ? callback : throw new ArgumentException(Properties.Resources.Dataset_SingleTarget_Message, name);
	}

	private static Func<CancellationToken, IAsyncEnumerator<T>> Open<T>(Func<CancellationToken, IEnumerable<T>> read)
	{
		Check(read);
		return cancellation =>
		{
			var items = read(cancellation) ?? throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);
			cancellation.ThrowIfCancellationRequested();
			return new RowIterator<T>(items.GetEnumerator() ?? throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message));
		};
	}

	private static Func<CancellationToken, IAsyncEnumerator<T>> Open<T>(Func<CancellationToken, IAsyncEnumerable<T>> read)
	{
		Check(read);
		return cancellation =>
		{
			var items = read(cancellation) ?? throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);
			cancellation.ThrowIfCancellationRequested();
			return items.GetAsyncEnumerator(cancellation) ?? throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);
		};
	}
	#endregion

	#region 读取限额
	/// <summary>本次读取的上限。行数和批次数针对整个来源，字节数按批次在内存中的估算开销计算。</summary>
	public sealed class Limits
	{
		/// <summary>总行数可以为零，其余三项必须为正值。</summary>
		public Limits(long maxRows, long maxBatches, int maxBatchRows, int maxBatchBytes)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(maxRows);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBatches);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBatchRows);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBatchBytes);

			this.MaxRows = maxRows;
			this.MaxBatches = maxBatches;
			this.MaxBatchRows = maxBatchRows;
			this.MaxBatchBytes = maxBatchBytes;
		}

		/// <summary>获取最多可交付的行数。</summary>
		public long MaxRows { get; }
		/// <summary>获取最多可交付的批数，包含空批次。</summary>
		public long MaxBatches { get; }
		/// <summary>获取单批行数上限。</summary>
		public int MaxBatchRows { get; }
		/// <summary>获取单批估算字节上限。</summary>
		public int MaxBatchBytes { get; }
		/// <summary>获取组批工作区上限，包含当前批次和可能暂存的一行。</summary>
		public long MaxWorkingBytes
		{
			get;
			init
			{
				ArgumentOutOfRangeException.ThrowIfNegative(value);
				field = value;
			}
		} = long.MaxValue;

		internal DatasetExecutor.Budget? Budget { get; init; }

		/// <summary>为驱动保留部分工作区，返回其余约束不变、组批工作上限不大于当前值的副本。</summary>
		public Limits WithMaxWorkingBytes(long maxWorkingBytes)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(maxWorkingBytes);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(maxWorkingBytes, this.MaxWorkingBytes);

			return new(this.MaxRows, this.MaxBatches, this.MaxBatchRows, this.MaxBatchBytes)
			{
				MaxWorkingBytes = maxWorkingBytes,
				Budget = this.Budget,
			};
		}
	}
	#endregion

	#region 行适配
	private sealed class RowIterator<T>(IEnumerator<T> iterator) : IAsyncEnumerator<T>
	{
		public T Current => iterator.Current;
		public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(iterator.MoveNext());

		public ValueTask DisposeAsync()
		{
			iterator.Dispose();
			return default;
		}
	}

	private sealed class RowReader<T> : DatasetReader
	{
		#region 私有变量
		private readonly Limits _limits;
		private Func<CancellationToken, IAsyncEnumerator<T>>? _open;
		private Func<T, ImmutableArray<object?>>? _project;
		private Func<EndInfo>? _getEndInfo;
		private IAsyncEnumerator<T>? _iterator;
		private ImmutableArray<object?> _pending;
		private long _pendingSize;
		private long _reserved;
		private bool _ended;
		private readonly Func<long>? _getNextSize;
		#endregion

		#region 构造函数
		internal RowReader(ResultSchema schema, Limits limits, Func<CancellationToken, IAsyncEnumerator<T>> open,
			Func<T, ImmutableArray<object?>> project, Func<EndInfo>? getEndInfo, Func<long>? getNextSize = null) : base(schema)
		{
			_limits = limits ?? throw new ArgumentNullException(nameof(limits));
			_open = open;
			_project = Check(project);
			_getEndInfo = getEndInfo;
			_getNextSize = getNextSize;
		}
		#endregion

		#region 读取与释放
		protected override async ValueTask<Step> OnReadAsync(CancellationToken cancellation)
		{
			// 上一批已经交给消费方，只留下跨批暂存行的额度。
			this.Release(_reserved - _pendingSize);
			if(_ended)
				return this.End(cancellation);

			if(_limits.MaxBatchBytes < RecordBatch.OVERHEAD)
				throw new InvalidDataException(Properties.Resources.Dataset_BatchTooSmall_Message);
			if(_limits.MaxWorkingBytes < RecordBatch.OVERHEAD)
				throw new InsufficientMemoryException(Properties.Resources.Execution_Memory_Message);

			_iterator ??= _open!(cancellation);
			var rows = ImmutableArray.CreateBuilder<ImmutableArray<object?>>(0);
			long size = RecordBatch.OVERHEAD;

			if(!_pending.IsDefault)
			{
				this.Reserve(RecordBatch.OVERHEAD);
				size += _pendingSize;
				rows.Add(_pending);
				_pending = default;
				_pendingSize = 0;
			}

			while(rows.Count < _limits.MaxBatchRows && (rows.Count == 0 || size < _limits.MaxBatchBytes && size < _limits.MaxWorkingBytes))
			{
				cancellation.ThrowIfCancellationRequested();
				if(rows.Count > 0 && _getNextSize != null)
				{
					long nextSize = _getNextSize();
					if(nextSize > _limits.MaxBatchBytes - size || nextSize > _limits.Budget!.Available)
						break;
				}

				bool more = await _iterator.MoveNextAsync();
				cancellation.ThrowIfCancellationRequested();

				if(!more)
				{
					_ended = true;
					break;
				}

				// 达到总额后仍需确认来源是否耗尽，但不得再读取 Current 或调用投影。
				if(rows.Count >= _limits.MaxRows - _rows)
					throw new InvalidDataException(Properties.Resources.Dataset_RowsExceeded_Message);
				if(_batches >= _limits.MaxBatches)
					throw new InvalidDataException(Properties.Resources.Dataset_BatchesExceeded_Message);
				if(rows.Count == 0)
					this.Reserve(RecordBatch.OVERHEAD);

				long number = _rows + rows.Count + 1;
				var row = this.Project(number, cancellation);
				long cost = RecordBatch.Measure(row);

				if(cost > _limits.MaxBatchBytes - RecordBatch.OVERHEAD)
					throw new InvalidDataException(string.Format(Properties.Resources.Dataset_RowTooLarge_Message, number));

				this.Reserve(cost);

				if(cost > _limits.MaxBatchBytes - size)
				{
					if(_batches >= _limits.MaxBatches - 1)
						throw new InvalidDataException(Properties.Resources.Dataset_BatchesExceeded_Message);

					_pending = row;
					_pendingSize = cost;
					break;
				}

				size += cost;
				rows.Add(row);
			}

			if(rows.Count == 0)
			{
				if(_batches > 0)
					return this.End(cancellation);

				this.Reserve(RecordBatch.OVERHEAD);
			}

			return Step.Next(new RecordBatch(this.Schema, rows.DrainToImmutable()));
		}

		protected override ValueTask OnDisposeAsync()
		{
			var iterator = _iterator;
			_iterator = null;
			_open = null;
			_project = null;
			_getEndInfo = null;
			_pending = default;
			_pendingSize = 0;
			this.Release(_reserved);

			return iterator?.DisposeAsync() ?? default;
		}
		#endregion

		#region 私有方法
		private ImmutableArray<object?> Project(long number, CancellationToken cancellation)
		{
			ImmutableArray<object?> row;

			try
			{
				var item = _iterator!.Current;
				cancellation.ThrowIfCancellationRequested();
				row = item is null ? default : _project!(item);
				cancellation.ThrowIfCancellationRequested();
			}
			catch(Exception error)
			{
				error.Data["Row"] = number;
				throw;
			}

			try
			{
				RecordBatch.Validate(this.Schema, row, nameof(row));
				return row;
			}
			catch(ArgumentException error)
			{
				throw new InvalidDataException(string.Format(Properties.Resources.Dataset_RowInvalid_Message, number), error);
			}
		}

		private Step End(CancellationToken cancellation)
		{
			cancellation.ThrowIfCancellationRequested();
			return _getEndInfo == null ? Step.End() :
				Step.End(_getEndInfo() ?? throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message));
		}

		private void Reserve(long size)
		{
			if(size > _limits.MaxWorkingBytes - _reserved || _limits.Budget?.TryReserve(size) == false)
				throw new InsufficientMemoryException(Properties.Resources.Execution_Memory_Message);

			_reserved += size;
		}

		private void Release(long size)
		{
			_limits.Budget?.Release(size);
			_reserved -= size;
		}
		#endregion
	}
	#endregion
}
