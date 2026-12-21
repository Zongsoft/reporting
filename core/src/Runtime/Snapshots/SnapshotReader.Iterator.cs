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

namespace Zongsoft.Reporting.Runtime.Snapshots;

partial class SnapshotReader
{
	/// <summary>同一游标顺序消费已验证的整片。多次打开同一正文只共享不可变的列规则和分片目录。</summary>
	private sealed class Iterator : IAsyncEnumerator<RecordBatch>
	{
		#region 私有变量
		private readonly SnapshotReader _owner;
		private readonly SnapshotManifest.Index.Body _body;
		private readonly int _batchLimit;
		private readonly int _maximumRows;
		private readonly CancellationTokenSource _source;
		private readonly Lock _sync = new();
		private TaskCompletionSource? _drained;
		private Task? _closing;
		private bool _moving;
		private bool _finished;
		private long _reserved;
		private byte[]? _buffer;
		private int[]? _ends;
		private int _part;
		private int _offset;
		private int _count;
		private int _batch;
		#endregion

		#region 构造函数
		public Iterator(SnapshotReader owner, SnapshotManifest.Index.Body body, int batchLimit, int maximumRows, CancellationToken cancellation)
		{
			_owner = owner;
			_body = body;
			_batchLimit = batchLimit;
			_maximumRows = maximumRows;
			_source = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
		}
		#endregion

		#region 公共属性
		public RecordBatch Current { get; private set; } = null!;
		#endregion

		#region 公共方法
		public async ValueTask<bool> MoveNextAsync()
		{
			lock(_sync)
			{
				if(_closing != null || _finished)
					return false;
				if(_moving)
					throw new InvalidOperationException(Properties.Resources.Snapshot_ReaderBusy_Message);

				_moving = true;
			}

			int index = _part;
			bool delivered = false;

			try
			{
				this.Current = null!;
				var cancellation = _source.Token;
				cancellation.ThrowIfCancellationRequested();

				if(_part == _body.Parts.Length)
					return false;

				if(_buffer == null)
					this.Allocate();

				var part = _body.Parts[_part];

				if(_batch == 0)
				{
					await _owner.ReadAsync(part, _buffer!, cancellation);
					_count = _body.Codec.Validate(_buffer.AsSpan(0, part.RawLength), part.Rows, _ends, _batchLimit, _maximumRows, cancellation);
					_offset = SnapshotCodec.HEADER_SIZE;
				}

				int rows = _ends![_batch] - (_batch == 0 ? 0 : _ends[_batch - 1]);
				var batch = _body.Codec.Decode(_buffer.AsSpan(0, part.RawLength), ref _offset, rows, cancellation);

				if(++_batch == _count)
				{
					if(_offset != part.RawLength)
						throw new InvalidDataException(string.Format(Properties.Resources.Snapshot_PartLength_Message, part.Number));

					_batch = 0;
					_part++;
				}

				lock(_sync)
				{
					// 在关闭与交付之间确定唯一顺序，停止后不再发布已解码的批次。
					cancellation.ThrowIfCancellationRequested();
					this.Current = batch;
					_moving = false;
					delivered = true;
				}

				return true;
			}
			catch(Exception error)
			{
				if(index < _body.Parts.Length)
					error.Data["Part"] = _body.Parts[index].Number;

				throw;
			}
			finally
			{
				if(!delivered)
				{
					lock(_sync)
					{
						this.Release();
						_moving = false;
						_drained?.TrySetResult();
					}
				}
			}
		}
		#endregion

		#region 私有方法
		private void Allocate()
		{
			long size = GetWorkingSize(_body, _batchLimit);

			if(!_owner._budget.TryReserve(size))
				throw new InsufficientMemoryException(Properties.Resources.Snapshot_InsufficientMemory_Message);

			// 分配过程中发生异常时由 MoveNextAsync 的终结路径统一退回预留。
			_reserved = size;
			_buffer = new byte[_body.BufferSize];
			_ends = new int[_body.MaximumRows];
		}

		private void Release()
		{
			this.Current = null!;
			_buffer = null;
			_ends = null;
			_finished = true;

			if(_reserved != 0)
			{
				_owner._budget.Release(_reserved);
				_reserved = 0;
			}
		}
		#endregion

		#region 资源释放
		public ValueTask DisposeAsync()
		{
			lock(_sync)
			{
				if(_closing != null)
					return new(_closing);

				if(!_moving)
				{
					this.Release();
					_source.Dispose();
					_closing = Task.CompletedTask;
					return default;
				}

				// 异步发出停止信号。只有推进操作退出并关闭流后才结束借用。
				_drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
				_closing = this.CloseAsync(_drained.Task);
				return new(_closing);
			}
		}

		private async Task CloseAsync(Task drained)
		{
			try
			{
				await _source.CancelAsync();
			}
			finally
			{
				await drained;
				_source.Dispose();
			}
		}
		#endregion
	}
}
