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

using System.Buffers;
using System.IO.Compression;

using Zongsoft.IO.Compression;
using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Runtime.Snapshots;

/// <summary>串行交付同一候选的分片。物理写入器由候选的创建者持有，单份正文不能封存整个候选。</summary>
internal sealed partial class SnapshotWriter : ReportExecutor.IStorage, IAsyncDisposable
{
	#region 私有变量
	private readonly ISnapshotStore.IWriter _writer;
	private readonly DatasetExecutor.Budget _budget;
	private readonly Compressor.Options _compression;
	private long _rawRemaining;
	private long _storedRemaining;
	private int _number;
	// 0 允许创建正文，1 正在写一份正文，-1 表示整个候选已失效。
	private int _state;
	#endregion

	#region 构造函数
	internal SnapshotWriter(ISnapshotStore.IWriter writer, DatasetExecutor.Budget budget, Compressor.Options compression = default,
		long rawLimit = long.MaxValue, long storedLimit = long.MaxValue)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(budget);
		ArgumentOutOfRangeException.ThrowIfNegative(rawLimit);
		ArgumentOutOfRangeException.ThrowIfNegative(storedLimit);

		_compression = ValidateCompression(compression);

		_writer = writer;
		_budget = budget;
		_rawRemaining = rawLimit;
		_storedRemaining = storedLimit;
	}
	#endregion

	#region 内部方法
	internal BodyWriter CreateWriter(ResultSchema schema, string name = "", long maxRows = long.MaxValue, long maxBatches = long.MaxValue) =>
		new(this, new SnapshotCodec(schema), name, maxRows, maxBatches);
	#endregion

	#region 私有方法
	private static Compressor.Options ValidateCompression(Compressor.Options compression)
	{
		if(compression.IsEmpty)
			return default;

		bool brotli = string.Equals(compression.Name, "br", StringComparison.OrdinalIgnoreCase) ||
			string.Equals(compression.Name, Compressor.Brotli, StringComparison.OrdinalIgnoreCase);

		if(!brotli || !Compressor.IsSupported(compression.Name, blocked: true))
			throw new ArgumentException(Properties.Resources.Snapshot_Compression_Message, nameof(compression));

		return new(Compressor.Brotli, compression.Threshold);
	}

	private void Enter()
	{
		if(Interlocked.CompareExchange(ref _state, 1, 0) != 0)
			throw new InvalidOperationException(Properties.Resources.Snapshot_WriterUnavailable_Message);
	}

	private void Exit(BodyWriter writer)
	{
		if(writer.Completion != null)
			_bodies?.Add(writer.Body!);

		Volatile.Write(ref _state, writer.Completion != null ? 0 : -1);
	}

	// 以目标容量约束压缩收益。只有空间不足时允许丢弃试压结果，禁止扩大目标后重试。
	private int TryCompress(ReadOnlySpan<byte> raw, Span<byte> destination)
	{
		var status = Compressor.Compress(_compression.Name, raw, destination, out int written, CompressionLevel.Fastest);

		return status switch
		{
			OperationStatus.Done when written > 0 && written <= destination.Length => written,
			OperationStatus.DestinationTooSmall => 0,
			_ => throw new InvalidDataException(Properties.Resources.Snapshot_Compression_Message),
		};
	}

	private async ValueTask<SnapshotManifest.Index.Part> WriteAsync(byte[] buffer, int length, int rows, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		if(_number >= SnapshotManifest.Index.MAXIMUM_PARTS || length > _rawRemaining)
			throw new InvalidDataException(Properties.Resources.Snapshot_LimitExceeded_Message);

		ReadOnlyMemory<byte> payload = buffer.AsMemory(0, length);
		byte[]? extra = null;
		string? compression = null;

		try
		{
			if(_compression.CanCompress(length))
			{
				int limit = length * 7 / 8;
				var trial = buffer.AsMemory(length);

				if(trial.Length < limit)
				{
					extra = _budget.TryAllocate(limit);
					trial = extra.AsMemory();
				}

				if(!trial.IsEmpty)
				{
					int written = this.TryCompress(payload.Span, trial.Span[..limit]);

					if(written > 0)
					{
						payload = trial[..written];
						compression = "br";
					}
				}
			}

			if(payload.Length > _storedRemaining)
				throw new InvalidDataException(Properties.Resources.Snapshot_LimitExceeded_Message);

			var digest = Common.Checksum.Compute("SHA256", payload.Span);
			var part = new SnapshotManifest.Index.Part(_number, rows, payload.Length, length, compression, digest);

			cancellation.ThrowIfCancellationRequested();
			await _writer.WriteAsync(part.Number, payload, cancellation);

			// 写入成功后结转额度并推进全局片号。调用方登记分片前不再检查取消。
			_rawRemaining -= length;
			_storedRemaining -= part.Length;
			_number++;
			return part;
		}
		finally
		{
			if(extra != null)
				_budget.Release(extra.Length);
		}
	}
	#endregion
}
