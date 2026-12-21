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

using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Runtime.Snapshots;

/// <summary>按已绑定的字段顺序读写一个完整的 ZSB1 分片。可变游标和缓冲均归调用者所有。</summary>
internal sealed partial class SnapshotCodec
{
	#region 常量定义
	internal const int HEADER_SIZE = 12;
	internal const int MAXIMUM_ROWS = 4096;
	internal const int MAXIMUM_COLUMNS = 64;
	internal const int MAXIMUM_LENGTH = ISnapshotStore.MAXIMUM_PART_LENGTH;

	// 保守估算批次及外层数组、每行数组和引用槽。字符串与装箱值另按列计量。
	private const int BATCH_OVERHEAD = 128;
	private const int ROW_OVERHEAD = 64;
	private const int VALUE_OVERHEAD = 40;
	#endregion

	#region 私有变量
	private readonly Column[] _columns;
	private readonly int _bitmap;
	#endregion

	#region 构造函数
	internal SnapshotCodec(ResultSchema schema)
	{
		ArgumentNullException.ThrowIfNull(schema);

		if(schema.Fields.Length > MAXIMUM_COLUMNS)
			throw new ArgumentException(Properties.Resources.Snapshot_LimitExceeded_Message, nameof(schema));

		this.Schema = schema;
		_columns = new Column[schema.Fields.Length];

		for(int i = 0; i < _columns.Length; i++)
			_columns[i] = new Column(schema.Fields[i]);

		_bitmap = (_columns.Length + 7) / 8;
	}
	#endregion

	#region 内部属性
	internal ResultSchema Schema { get; }
	#endregion

	#region 分片编码
	internal void WriteHeader(Span<byte> destination, int rows)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, MAXIMUM_ROWS);

		if(destination.Length < HEADER_SIZE)
			throw new ArgumentException(Properties.Resources.Snapshot_LimitExceeded_Message, nameof(destination));

		"ZSB1"u8.CopyTo(destination);
		BinaryPrimitives.WriteInt32LittleEndian(destination[4..], rows);
		BinaryPrimitives.WriteInt32LittleEndian(destination[8..], _columns.Length);
	}

	/// <summary>计量一行的空值位图、变长前缀和非空字段，不含分片头。</summary>
	internal int Measure(ImmutableArray<object?> row) => this.Measure(row, out _);

	/// <summary>同时计量一行单独解码为批次时需要的空间，确保写出的行能够在当前限额内读回。</summary>
	internal int Measure(ImmutableArray<object?> row, out int batchSize)
	{
		if(row.IsDefault || row.Length != _columns.Length)
			throw new ArgumentException(Properties.Resources.Batch_InvalidWidth_Message, nameof(row));

		int size = _bitmap;
		batchSize = BATCH_OVERHEAD + ROW_OVERHEAD + row.Length * IntPtr.Size;

		for(int i = 0; i < row.Length; i++)
		{
			if(!ScalarValue.Matches(_columns[i].Field, row[i]))
				throw new ArgumentException(string.Format(Properties.Resources.Batch_InvalidValue_Message, _columns[i].Field.Name), nameof(row));

			if(row[i] is { } value)
			{
				size = checked(size + _columns[i].Measure(value));
				batchSize = checked(batchSize + (value switch
				{
					bool => 0,
					string text => GetStringSize(text.Length),
					_ => VALUE_OVERHEAD,
				}));
			}
		}

		return size;
	}

	/// <summary>将已计量的行写入精确长度的目标切片。</summary>
	internal void Write(ImmutableArray<object?> row, Span<byte> destination)
	{
		if(row.IsDefault || row.Length != _columns.Length)
			throw new ArgumentException(Properties.Resources.Batch_InvalidWidth_Message, nameof(row));
		if(destination.Length < _bitmap || destination.Length > MAXIMUM_LENGTH - HEADER_SIZE)
			throw new ArgumentException(Properties.Resources.Snapshot_LimitExceeded_Message, nameof(destination));

		destination[.._bitmap].Clear();
		int offset = _bitmap;

		for(int i = 0; i < _columns.Length; i++)
		{
			if(row[i] is { } value)
				offset += _columns[i].Write(value, destination[offset..]);
			else if(_columns[i].Field.Nullable)
				destination[i / 8] |= (byte)(1 << (i % 8));
			else
				throw new ArgumentException(string.Format(Properties.Resources.Batch_InvalidValue_Message, _columns[i].Field.Name), nameof(row));
		}

		if(offset != destination.Length)
			throw InvalidContent(offset);
	}
	#endregion

	#region 验证和解码
	/// <summary>验证完整分片并记录每批的累计结束行号。返回前不创建行数组或单元格对象。</summary>
	internal int Validate(ReadOnlySpan<byte> data, int rows, Span<int> ends, int batchLimit, int maximumRows, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchLimit);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);

		if(data.Length is < HEADER_SIZE or > MAXIMUM_LENGTH || !data[..4].SequenceEqual("ZSB1"u8))
			throw InvalidContent(0);
		if(rows is < 1 or > MAXIMUM_ROWS || BinaryPrimitives.ReadInt32LittleEndian(data[4..]) != rows || rows > (data.Length - HEADER_SIZE) / _bitmap)
			throw InvalidContent(4);
		if(BinaryPrimitives.ReadInt32LittleEndian(data[8..]) != _columns.Length)
			throw InvalidContent(8);
		if(ends.Length < rows)
			throw new ArgumentException(Properties.Resources.Snapshot_LimitExceeded_Message, nameof(ends));

		var source = new Source(data, HEADER_SIZE);
		int count = 0, start = 0, used = BATCH_OVERHEAD;

		for(int i = 0; i < rows; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			int cost = this.ReadRow(ref source, i, null);

			if(cost > batchLimit - BATCH_OVERHEAD)
				throw new InvalidDataException(string.Format(Properties.Resources.Snapshot_BatchLimit_Message, i + 1));

			if(cost > batchLimit - used || i - start == maximumRows)
			{
				ends[count++] = i;
				start = i;
				used = BATCH_OVERHEAD;
			}

			used += cost;
		}

		if(source.Offset != data.Length)
			throw InvalidContent(source.Offset);

		ends[count++] = rows;
		return count;
	}

	/// <summary>从已完整验证的同一分片还原一批。仅在成功构造批次后推进偏移。</summary>
	internal RecordBatch Decode(ReadOnlySpan<byte> data, ref int offset, int rows, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		if(data.Length > MAXIMUM_LENGTH || offset < HEADER_SIZE || offset > data.Length ||
			rows is < 1 or > MAXIMUM_ROWS || rows > (data.Length - offset) / _bitmap)
			throw InvalidContent(offset);

		var source = new Source(data, offset);
		var result = new ImmutableArray<object?>[rows];

		for(int i = 0; i < rows; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			var cells = new object?[_columns.Length];
			this.ReadRow(ref source, i, cells);
			result[i] = ImmutableCollectionsMarshal.AsImmutableArray(cells);
		}

		var batch = new RecordBatch(this.Schema, ImmutableCollectionsMarshal.AsImmutableArray(result));
		offset = source.Offset;
		return batch;
	}
	#endregion

	#region 私有方法
	private static int GetStringSize(int length) => checked(32 + length * 2);

	private int ReadRow(ref Source source, int row, object?[]? cells)
	{
		int start = source.Offset;
		var mask = source.Take(_bitmap);
		int width = _columns.Length;

		if(width % 8 != 0 && mask[^1] >> (width % 8) != 0)
			throw InvalidContent(source.Offset - 1);

		int cost = ROW_OVERHEAD + width * IntPtr.Size;
		int column = 0;

		try
		{
			for(; column < width; column++)
			{
				if((mask[column / 8] & 1 << (column % 8)) != 0)
				{
					if(!_columns[column].Field.Nullable)
						throw InvalidContent(start + column / 8);

					continue;
				}

				var value = _columns[column].Read(ref source, cells != null, out int charge);
				cost = checked(cost + charge);

				if(cells != null)
					cells[column] = value;
			}
		}
		catch(Exception error) when(error is ArgumentException or InvalidDataException or OverflowException)
		{
			throw new InvalidDataException(string.Format(Properties.Resources.Snapshot_InvalidCell_Message, row + 1, column + 1), error);
		}

		return cost;
	}

	private static InvalidDataException InvalidContent(int offset) =>
		new(string.Format(Properties.Resources.Snapshot_InvalidContent_Message, offset));
	#endregion
}
