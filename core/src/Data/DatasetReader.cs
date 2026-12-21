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

using System.Diagnostics.CodeAnalysis;

namespace Zongsoft.Reporting.Data;

/// <summary>一次性读取数据集。只有驱动确认终点并成功释放资源后才能取得完成信息。</summary>
public abstract partial class DatasetReader : IAsyncDisposable
{
	#region 私有变量
	private readonly Lock _sync = new();
	private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private CancellationTokenSource? _source;
	private Completion? _completion;
	private Task? _stopping;
	private bool _moving;
	private bool _closing;
	private long _batches;
	private long _rows;
	private bool _rejected;
	#endregion

	#region 构造函数
	/// <summary>指定此来源的固定结构。</summary>
	protected DatasetReader(ResultSchema schema) => this.Schema = schema ?? throw new ArgumentNullException(nameof(schema));
	#endregion

	#region 公共属性
	/// <summary>获取数据集结构。</summary>
	public ResultSchema Schema { get; }
	internal bool Rejected => Volatile.Read(ref _rejected);
	#endregion

	#region 公共方法
	/// <summary>将已授权的批次流适配为一次性读取器。空结果至少包含一个有结构的空批次。</summary>
	public static DatasetReader Create(ResultSchema schema, IAsyncEnumerable<RecordBatch> batches, EndInfo? end = null) =>
		new Batches(schema, batches ?? throw new ArgumentNullException(nameof(batches)), end);

	/// <summary>返回单次消费的批次序列，实际领取发生在获取枚举器时。</summary>
	public IAsyncEnumerable<RecordBatch> ReadAsync(CancellationToken cancellation = default) => new BatchEnumerable(this, cancellation);

	/// <summary>尝试获取已验证的来源完成信息。主动放弃、取消和清理失败均无完成信息。</summary>
	public bool TryGetCompletion([NotNullWhen(true)] out Completion? completion) =>
		(completion = Volatile.Read(ref _completion)) != null;
	#endregion

	#region 驱动方法
	/// <summary>推进到下一批或返回来源已核实的终点。</summary>
	protected abstract ValueTask<Step> OnReadAsync(CancellationToken cancellation);
	/// <summary>释放本读取器已接管的资源。由基类调用一次。</summary>
	protected abstract ValueTask OnDisposeAsync();
	#endregion

	#region 私有方法
	private async ValueTask<RecordBatch?> NextAsync()
	{
		lock(_sync)
		{
			if(_moving || _closing)
			{
				Volatile.Write(ref _rejected, true);
				throw new InvalidOperationException(Properties.Resources.Dataset_ReaderUnavailable_Message);
			}

			_moving = true;
		}

		var token = _source!.Token;
		Step step;

		try
		{
			token.ThrowIfCancellationRequested();
			step = await this.OnReadAsync(token);
			token.ThrowIfCancellationRequested();

			if(step.Batch != null)
			{
				if(step.Batch.Schema != this.Schema)
					throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);

				lock(_sync)
				{
					if(_closing)
						throw new OperationCanceledException(token);

					_rows = checked(_rows + step.Batch.Rows.Length);
					_batches = checked(_batches + 1);
					_moving = false;
					return step.Batch;
				}
			}

			if(step.Info == null || _batches == 0 || step.Info.ExpectedRows is long expected && expected != _rows)
				throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);
		}
		catch(Exception error)
		{
			await this.FinishAsync(null, error);
			throw;
		}

		await this.FinishAsync(step.Info, null);
		return null;
	}

	private async ValueTask FinishAsync(EndInfo? end, Exception? failure)
	{
		bool abandoned;

		lock(_sync)
		{
			abandoned = _closing;
			_closing = true;
			_moving = false;
		}

		var token = _source!.Token;
		await this.CloseAsync(abandoned ? null : end);

		try
		{
			await _closed.Task;
		}
		catch(Exception error) when(failure != null)
		{
			failure.Data["Reader.Dispose"] = error;
		}

		if(end != null)
		{
			token.ThrowIfCancellationRequested();

			if(abandoned)
				throw new OperationCanceledException(token);
		}
	}

	private async Task CloseAsync(EndInfo? end)
	{
		try
		{
			try
			{
				if(_stopping != null)
					await _stopping;
			}
			finally
			{
				await this.OnDisposeAsync();
			}

			if(end != null && !_source!.IsCancellationRequested)
				Volatile.Write(ref _completion, new Completion(_batches, _rows, end));

			_closed.TrySetResult();
		}
		catch(Exception error)
		{
			_closed.TrySetException(error);
		}
		finally
		{
			_source?.Dispose();
		}
	}
	#endregion

	#region 资源释放
	/// <summary>停止新读取，等待已进入的推进操作退出并共享关闭结果。</summary>
	public ValueTask DisposeAsync()
	{
		lock(_sync)
		{
			if(_closing)
				return new(_closed.Task);

			_closing = true;

			if(_moving)
			{
				_stopping = _source!.CancelAsync();
				return new(_closed.Task);
			}
		}

		_ = this.CloseAsync(null);

		return new(_closed.Task);
	}
	#endregion

	#region 嵌套类型
	private sealed class BatchEnumerable(DatasetReader reader, CancellationToken cancellation) : IAsyncEnumerable<RecordBatch>
	{
		public IAsyncEnumerator<RecordBatch> GetAsyncEnumerator(CancellationToken cancellationToken = default)
		{
			lock(reader._sync)
			{
				if(reader._source != null || reader._closing)
				{
					Volatile.Write(ref reader._rejected, true);
					throw new InvalidOperationException(Properties.Resources.Dataset_ReaderUnavailable_Message);
				}

				reader._source = CancellationTokenSource.CreateLinkedTokenSource(cancellation, cancellationToken);
				return new Iterator(reader);
			}
		}
	}

	private sealed class Iterator(DatasetReader reader) : IAsyncEnumerator<RecordBatch>
	{
		private bool _ended;
		public RecordBatch Current { get; private set; } = null!;

		public async ValueTask<bool> MoveNextAsync()
		{
			if(_ended)
				return false;

			this.Current = (await reader.NextAsync())!;
			_ended = this.Current == null;
			return !_ended;
		}

		public ValueTask DisposeAsync()
		{
			this.Current = null!;
			return reader.DisposeAsync();
		}
	}

	private sealed class Batches(ResultSchema schema, IAsyncEnumerable<RecordBatch> batches, EndInfo? end) : DatasetReader(schema)
	{
		private IAsyncEnumerator<RecordBatch>? _iterator;

		protected override async ValueTask<Step> OnReadAsync(CancellationToken cancellation)
		{
			_iterator ??= batches.GetAsyncEnumerator(cancellation);
			return await _iterator.MoveNextAsync() ? Step.Next(_iterator.Current) : Step.End(end ?? EndInfo.Empty);
		}

		protected override ValueTask OnDisposeAsync() => _iterator?.DisposeAsync() ?? default;
	}
	#endregion
}
