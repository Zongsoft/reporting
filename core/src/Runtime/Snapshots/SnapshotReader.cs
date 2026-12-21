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

using Zongsoft.IO.Compression;
using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Runtime.Snapshots;

/// <summary>按已核实的索引独立打开分片。业务调用者应在定位结果前核实访问资格。</summary>
internal sealed partial class SnapshotReader
{
	#region 私有变量
	private readonly ISnapshotStore _store;
	private readonly SnapshotManifest.Index? _index;
	private readonly ISnapshotStore.Key _key;
	private readonly DatasetExecutor.Budget _budget;
	#endregion

	#region 构造函数
	internal SnapshotReader(ISnapshotStore store, SnapshotManifest.Index index, DatasetExecutor.Budget budget) :
		this(store, index.Key, budget) => _index = index;

	internal SnapshotReader(ISnapshotStore store, ISnapshotStore.Key key, DatasetExecutor.Budget budget)
	{
		ArgumentNullException.ThrowIfNull(store);
		key.Validate();
		ArgumentNullException.ThrowIfNull(budget);

		if(!Compressor.IsSupported(Compressor.Brotli, blocked: true))
			throw new NotSupportedException(Properties.Resources.Snapshot_Compression_Message);

		_store = store;
		_key = key;
		_budget = budget;
	}
	#endregion

	#region 内部方法
	/// <summary>计入整片缓冲、分批终点和一批解码空间。零行正文无需打开游标。</summary>
	internal static long GetWorkingSize(SnapshotManifest.Index.Body body, int batchLimit) =>
		body.Parts.IsEmpty ? 0 : body.BufferSize + body.MaximumRows * sizeof(int) + (long)batchLimit;

	/// <summary>创建独立游标。首次推进时才为当前正文预留工作区。</summary>
	internal IAsyncEnumerator<RecordBatch> Open(string name, int batchLimit, int maximumRows, CancellationToken cancellation)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchLimit);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);

		if(_index == null)
			throw new InvalidOperationException(Properties.Resources.Execution_Unavailable_Message);

		return new Iterator(this, _index.Resolve(name), batchLimit, maximumRows, cancellation);
	}

	/// <summary>读取已封存正文。计算输入需要显式空批次，普通结果直接结束。</summary>
	internal async IAsyncEnumerable<RecordBatch> ReadAsync(SnapshotManifest.Index.Body body, ReportExecutor.Limits limits,
		bool calculation, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		if(body.Parts.IsEmpty)
		{
			if(calculation)
				yield return new RecordBatch(body.Schema, []);

			yield break;
		}

		await using var iterator = new Iterator(this, body, limits.BatchBytes, limits.BatchRows, cancellation);

		while(await iterator.MoveNextAsync())
			yield return iterator.Current;
	}
	#endregion

	#region 私有方法
	private async ValueTask ReadAsync(SnapshotManifest.Index.Part part, byte[] buffer, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		// 原片直接读入解码区。压缩片紧跟解码区，尾部多读一字节以确认文件边界。
		var input = buffer.AsMemory(part.Compression == null ? 0 : part.RawLength, part.Length + 1);
		var stream = await _store.OpenAsync(_key, part.Number, cancellation);
		Exception? failure = null;

		try
		{
			int count = await stream.ReadAtLeastAsync(input, input.Length, throwOnEndOfStream: false, cancellationToken: cancellation);

			if(count != part.Length)
				throw new InvalidDataException(string.Format(Properties.Resources.Snapshot_PartLength_Message, part.Number));
		}
		catch(Exception error)
		{
			failure = error;
			throw;
		}
		finally
		{
			try
			{
				await stream.DisposeAsync();
			}
			catch(Exception error) when(failure != null)
			{
				failure.Data["Dispose"] = error;
			}
		}

		cancellation.ThrowIfCancellationRequested();
		var stored = input.Span[..part.Length];

		if(!part.Digest.Verify(stored))
			throw new InvalidDataException(string.Format(Properties.Resources.Snapshot_PartDigest_Message, part.Number));

		if(part.Compression != null)
		{
			var status = Compressor.Decompress(Compressor.Brotli, stored, buffer.AsSpan(0, part.RawLength), out int written);

			if(status != OperationStatus.Done || written != part.RawLength)
				throw new InvalidDataException(string.Format(Properties.Resources.Snapshot_PartCompression_Message, part.Number));
		}
	}
	#endregion
}
