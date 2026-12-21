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

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Runtime.Snapshots;

partial class SnapshotWriter
{
	/// <summary>跨批次组片，只有成功核对来源并写完尾片后才交出正文。</summary>
	internal sealed class BodyWriter : DatasetExecutor.Writer
	{
		#region 私有变量
		private readonly SnapshotWriter _owner;
		private readonly SnapshotCodec _codec;
		private readonly ImmutableArray<SnapshotManifest.Index.Part>.Builder _parts = ImmutableArray.CreateBuilder<SnapshotManifest.Index.Part>(0);
		private byte[]? _buffer;
		private int _length = SnapshotCodec.HEADER_SIZE;
		private int _rows;
		#endregion

		#region 构造函数
		internal BodyWriter(SnapshotWriter owner, SnapshotCodec codec, string name, long maxRows, long maxBatches) :
			base(name, codec.Schema, owner._budget, maxRows, maxBatches)
		{
			owner.Enter();
			_owner = owner;
			_codec = codec;
		}
		#endregion

		#region 内部属性
		internal SnapshotManifest.Index.Body? Body { get; private set; }
		#endregion

		#region 重写方法
		protected override async ValueTask OnAppendAsync(RecordBatch batch, CancellationToken cancellation)
		{
			int batchLimit = _owner._context?.Input.Limits.BatchBytes ?? int.MaxValue;
			long position = this.RowCount;

			foreach(var row in batch.Rows)
			{
				cancellation.ThrowIfCancellationRequested();
				int size = _codec.Measure(row, out int batchSize);
				position++;

				if(batchSize > batchLimit)
					throw new InvalidDataException(string.Format(Properties.Resources.Snapshot_BatchLimit_Message, position));

				if(size > SnapshotCodec.MAXIMUM_LENGTH - SnapshotCodec.HEADER_SIZE)
					throw new InvalidDataException(Properties.Resources.Snapshot_LimitExceeded_Message);

				_buffer ??= this.Budget.TryAllocate(SnapshotCodec.MAXIMUM_LENGTH) ??
					throw new InsufficientMemoryException(Properties.Resources.Snapshot_InsufficientMemory_Message);

				if(_rows == SnapshotCodec.MAXIMUM_ROWS || size > _buffer.Length - _length)
					await this.FlushAsync(cancellation);

				_codec.Write(row, _buffer.AsSpan(_length, size));
				_length += size;
				_rows++;
			}
		}

		protected override async ValueTask OnSealAsync(CancellationToken cancellation)
		{
			if(_rows > 0)
				await this.FlushAsync(cancellation);

			var body = new SnapshotManifest.Index.Body(_codec, this.RowCount, _parts.DrainToImmutable());

			if(_owner._context?.Input.Limits is { } limits && SnapshotReader.GetWorkingSize(body, limits.BatchBytes) > limits.WorkingBytes)
				throw new InsufficientMemoryException(Properties.Resources.Snapshot_InsufficientMemory_Message);

			this.Body = body;
		}

		protected override ValueTask OnDisposeAsync()
		{
			if(_buffer != null)
			{
				this.Budget.Release(_buffer.Length);
				_buffer = null;
			}

			_owner.Exit(this);
			return default;
		}
		#endregion

		#region 私有方法
		private async ValueTask FlushAsync(CancellationToken cancellation)
		{
			_codec.WriteHeader(_buffer, _rows);

			if(_parts.Count == _parts.Capacity)
				_parts.Capacity = Math.Min(SnapshotManifest.Index.MAXIMUM_PARTS, Math.Max(4, _parts.Count * 2));

			var part = await _owner.WriteAsync(_buffer!, _length, _rows, cancellation);
			_parts.Add(part);
			_rows = 0;
			_length = SnapshotCodec.HEADER_SIZE;
			cancellation.ThrowIfCancellationRequested();
		}
		#endregion
	}
}
