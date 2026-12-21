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

namespace Zongsoft.Reporting.Data;

partial class DatasetExecutor
{
	/// <summary>一份正文的写入边界。成功接收后才累计数量，来源关闭并核对完成信息后才能封存。</summary>
	internal abstract class Writer : IAsyncDisposable
	{
		#region 私有变量
		private readonly Lock _sync = new();
		private readonly long _maxRows;
		private readonly long _maxBatches;
		private TaskCompletionSource? _closing;
		private bool _busy;
		private bool _failed;
		#endregion

		#region 构造函数
		protected Writer(string name, ResultSchema schema, Budget budget, long maxRows, long maxBatches)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(maxRows);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBatches);

			this.Name = name;
			this.Schema = schema;
			this.Budget = budget;
			_maxRows = maxRows;
			_maxBatches = maxBatches;
		}
		#endregion

		#region 内部属性
		internal string Name { get; }
		internal ResultSchema Schema { get; }
		internal Budget Budget { get; }
		internal long BatchCount { get; private set; }
		internal long RowCount { get; private set; }
		internal DatasetReader.Completion? Completion { get; private set; }
		#endregion

		#region 内部方法
		internal async ValueTask AppendAsync(RecordBatch batch, CancellationToken cancellation)
		{
			this.Enter();
			bool success = false;

			try
			{
				cancellation.ThrowIfCancellationRequested();
				ArgumentNullException.ThrowIfNull(batch);

				if(batch.Schema != this.Schema)
					throw new InvalidDataException(string.Format(Properties.Resources.Dataset_SchemaMismatch_Message, this.Name));
				if(this.BatchCount >= _maxBatches)
					throw new InvalidDataException(string.Format(Properties.Resources.Dataset_BatchLimit_Message, this.Name));
				if(batch.Rows.Length > _maxRows - this.RowCount)
					throw new InvalidDataException(string.Format(Properties.Resources.Dataset_RowLimit_Message, this.Name));

				await this.OnAppendAsync(batch, cancellation);
				cancellation.ThrowIfCancellationRequested();
				this.BatchCount++;
				this.RowCount += batch.Rows.Length;
				success = true;
			}
			finally
			{
				this.Exit(success);
			}
		}

		internal async ValueTask SealAsync(DatasetReader.Completion completion, CancellationToken cancellation)
		{
			this.Enter();

			try
			{
				cancellation.ThrowIfCancellationRequested();

				if(completion == null || this.BatchCount == 0 || completion.BatchCount != this.BatchCount ||
					completion.RowCount != this.RowCount || completion.ExpectedRows is long expected && expected != this.RowCount)
					throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);

				await this.OnSealAsync(cancellation);
				this.Completion = completion;
			}
			finally
			{
				this.Exit(this.Completion != null);
			}
		}
		#endregion

		#region 虚拟方法
		protected abstract ValueTask OnAppendAsync(RecordBatch batch, CancellationToken cancellation);
		protected abstract ValueTask OnSealAsync(CancellationToken cancellation);
		protected abstract ValueTask OnDisposeAsync();
		#endregion

		#region 私有方法
		private void Enter()
		{
			lock(_sync)
			{
				if(_busy || _failed || _closing != null || this.Completion != null)
					throw new InvalidOperationException(Properties.Resources.Dataset_WriterUnavailable_Message);

				_busy = true;
			}
		}

		private void Exit(bool success)
		{
			TaskCompletionSource? closing;

			lock(_sync)
			{
				_failed = !success;
				_busy = false;
				closing = _closing;
			}

			if(closing != null)
				_ = this.CloseAsync(closing);
		}

		private async Task CloseAsync(TaskCompletionSource closing)
		{
			try
			{
				await this.OnDisposeAsync();
				closing.SetResult();
			}
			catch(Exception error)
			{
				closing.SetException(error);
			}
		}
		#endregion

		#region 资源释放
		public ValueTask DisposeAsync()
		{
			lock(_sync)
			{
				if(_closing != null)
					return new(_closing.Task);

				_closing = new(TaskCreationOptions.RunContinuationsAsynchronously);

				if(_busy)
					return new(_closing.Task);
			}

			_ = this.CloseAsync(_closing);
			return new(_closing.Task);
		}
		#endregion
	}
}
