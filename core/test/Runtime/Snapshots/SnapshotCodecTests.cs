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

using System.Text;
using System.Buffers.Binary;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

public class SnapshotCodecTests
{
	#region 编码与还原
	[Fact]
	public void MatchesLittleEndianWireFormat()
	{
		var codec = new SnapshotCodec(new ResultSchema([
			new("text", "Text", FieldType.String, false, FieldRole.Dimension),
			new("count", "Count", FieldType.Int64, false, FieldRole.Measure),
			new("price", "Price", FieldType.Decimal, false, FieldRole.Measure, 8, 2),
			new("active", "Active", FieldType.Boolean, false, FieldRole.Detail),
			new("day", "Day", FieldType.Date, false, FieldRole.Detail),
			new("time", "Time", FieldType.Instant, false, FieldRole.Detail),
		]));
		var instant = new DateTimeOffset(1, TimeSpan.FromMinutes(-90));
		var data = Encode(codec, ["é", -2L, -1.20m, true, DateOnly.FromDayNumber(42), instant]);

		byte[] expected = [
			0x5a, 0x53, 0x42, 0x31, 1, 0, 0, 0, 6, 0, 0, 0,
			0, 2, 0, 0, 0, 0xc3, 0xa9,
			0xfe, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff,
			120, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0x80,
			1, 42, 0, 0, 0,
			1, 0, 0, 0, 0, 0, 0, 0, 0xa6, 0xff,
		];

		Assert.Equal(expected, data);
		var row = Assert.Single(Decode(codec, expected, 1).Rows);
		Assert.Equal("é", row[0]);
		Assert.Equal(-2L, row[1]);
		Assert.Equal(decimal.GetBits(-1.20m), decimal.GetBits(Assert.IsType<decimal>(row[2])));
		Assert.True(Assert.IsType<bool>(row[3]));
		Assert.Equal(DateOnly.FromDayNumber(42), row[4]);
		Assert.True(instant.EqualsExact(Assert.IsType<DateTimeOffset>(row[5])));
	}

	[Fact]
	public void PreservesNullsEmptyTextSignedZeroAndDecimalBits()
	{
		var codec = new SnapshotCodec(new ResultSchema([
			new("text", "Text", FieldType.String, true, FieldRole.Detail),
			new("value", "Value", FieldType.Decimal, true, FieldRole.Measure, 28, 2),
		]));
		var zero = new decimal(0, 0, 0, true, 4);
		const decimal NUMBER = -12345678901234567890123456.78m;
		var data = Encode(codec, [null, null], ["", zero], ["\0\U0001f600", NUMBER]);
		var rows = Decode(codec, data, 3).Rows;

		Assert.All(rows[0], Assert.Null);
		Assert.Equal("", rows[1][0]);
		Assert.Equal(decimal.GetBits(zero), decimal.GetBits(Assert.IsType<decimal>(rows[1][1])));
		Assert.Equal("\0\U0001f600", rows[2][0]);
		Assert.Equal(decimal.GetBits(NUMBER), decimal.GetBits(Assert.IsType<decimal>(rows[2][1])));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(7)]
	[InlineData(8)]
	[InlineData(9)]
	[InlineData(63)]
	[InlineData(64)]
	public void BitmapUsesTheLowBitsAndClearsReusedMemory(int width)
	{
		var codec = new SnapshotCodec(Columns(width));
		var row = Enumerable.Range(0, width).Select(i => i % 8 == 0 ? null : (object)false).ToImmutableArray();
		var data = Encode(codec, row);
		Assert.All(data[12..(12 + (width + 7) / 8)], value => Assert.Equal(1, value));
		Assert.Equal(row.ToArray(), Assert.Single(Decode(codec, data, 1).Rows).ToArray());

		if(width % 8 != 0)
		{
			data[12 + width / 8] |= 0x80;
			Reject(codec, data);
		}
	}

	[Fact]
	public void EnforcesSchemaAndValueContractsBeforeWriting()
	{
		Assert.Throws<ArgumentException>(() => new SnapshotCodec(Columns(65)));
		var codec = Single(FieldType.Decimal);
		Assert.Throws<ArgumentException>(() => codec.Measure(default));
		Assert.Throws<ArgumentException>(() => codec.Measure([]));
		Assert.Throws<ArgumentException>(() => codec.Measure([null]));
		Assert.Throws<ArgumentException>(() => codec.Measure([1L]));
		Assert.Throws<ArgumentException>(() => codec.Measure([1.001m]));
		Assert.Throws<ArgumentException>(() => codec.Measure([1000m]));
		Assert.Equal(17, codec.Measure([999.990m]));
		Assert.Throws<EncoderFallbackException>(() => Single(FieldType.String).Measure(["\ud800"]));
		Assert.Throws<ArgumentOutOfRangeException>(() => codec.WriteHeader(new byte[12], 0));
		Assert.Throws<ArgumentOutOfRangeException>(() => codec.WriteHeader(new byte[12], 4097));
		Assert.Throws<ArgumentException>(() => codec.WriteHeader(new byte[11], 1));
		Assert.Throws<ArgumentException>(() => codec.Write([null], new byte[1]));
		Assert.Throws<ArgumentException>(() => codec.Write([1m], new byte[16]));
		Assert.Throws<InvalidDataException>(() => codec.Write([1m], new byte[18]));
	}
	#endregion

	#region 整片校验
	[Fact]
	public void RejectsInvalidHeadersLengthsAndNulls()
	{
		var codec = Single(FieldType.String);
		var data = Encode(codec, ["hello"]);
		Reject(codec, []);
		Reject(codec, data[..11]);
		Reject(codec, data[..^1]);
		Reject(codec, [.. data, 0]);
		Reject(codec, data, 2);

		foreach(int index in new[] { 0, 3, 4, 8, 12 })
		{
			var invalid = data.ToArray();
			invalid[index] ^= 1;
			Reject(codec, invalid);
		}

		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(13), -1);
		Reject(codec, data);
		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(13), int.MaxValue);
		Reject(codec, data);
	}

	[Fact]
	public void RejectsInvalidScalars()
	{
		var boolean = Single(FieldType.Boolean);
		Reject(boolean, [.. Encode(boolean, [false])[..^1], 2]);

		var date = Single(FieldType.Date);
		var data = Encode(date, [DateOnly.MaxValue]);
		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(13), DateOnly.MaxValue.DayNumber + 1);
		Reject(date, data);

		var instant = Single(FieldType.Instant);
		data = Encode(instant, [DateTimeOffset.MinValue]);
		BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(21), 1);
		Reject(instant, data);
		BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(21), -841);
		Reject(instant, data);

		var amount = Single(FieldType.Decimal);
		data = Encode(amount, [1m]);
		data[25] = 1;
		Reject(amount, data);
		data[25] = 0;
		data[27] = 3;
		Reject(amount, data);
		data[27] = 0;
		BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(13), 1000);
		Reject(amount, data);
	}

	[Fact]
	public void CorruptLastRowFailsValidationAndDoesNotAdvanceTheDecoder()
	{
		var codec = Single(FieldType.String);
		var data = Encode(codec, ["ok"], ["ok"], ["ok"]);
		data[^1] = 0xff;
		var error = Assert.Throws<InvalidDataException>(() => codec.Validate(data, 3, new int[3], 1024, 1, TestContext.Current.CancellationToken));
		Assert.IsType<DecoderFallbackException>(error.InnerException);

		int offset = 12;
		Assert.Throws<InvalidDataException>(() => codec.Decode(data, ref offset, 3, TestContext.Current.CancellationToken));
		Assert.Equal(12, offset);
	}

	[Fact]
	public void AcceptsExactlyTheMaximumPartSizeAndRowCount()
	{
		var codec = Single(FieldType.String);
		var text = new string('x', SnapshotCodec.MAXIMUM_LENGTH - 17);
		var data = Encode(codec, [text]);
		Assert.Equal(SnapshotCodec.MAXIMUM_LENGTH, data.Length);
		Assert.Equal(text, Assert.Single(Decode(codec, data, 1).Rows)[0]);
		Reject(codec, [.. data, 0]);

		codec = new SnapshotCodec(Columns(1));
		data = Encode(codec, Enumerable.Repeat<ImmutableArray<object?>>([null], 4096).ToArray());
		var ends = new int[4096];
		Assert.Equal(4096, codec.Validate(data, 4096, ends, int.MaxValue, 1, TestContext.Current.CancellationToken));
		Assert.Equal(4096, ends[^1]);
		Assert.Throws<ArgumentException>(() => codec.Validate(data, 4096, new int[4095], int.MaxValue, 1, TestContext.Current.CancellationToken));
	}
	#endregion

	#region 批次与游标
	[Fact]
	public void PartitionsByBothMemoryAndRowsWithIndependentOffsets()
	{
		var codec = Single(FieldType.Int64);
		var data = Encode(codec, [1L], [2L], [3L], [4L], [5L]);
		int cost = 64 + IntPtr.Size + 40;
		var ends = new int[5];

		Assert.Throws<InvalidDataException>(() => codec.Validate(data, 5, ends, 127 + cost, 5, TestContext.Current.CancellationToken));
		Assert.Equal(5, codec.Validate(data, 5, ends, 127 + 2 * cost, 5, TestContext.Current.CancellationToken));
		Assert.Equal(3, codec.Validate(data, 5, ends, 128 + 2 * cost, 5, TestContext.Current.CancellationToken));
		Assert.Equal(new[] { 2, 4, 5 }, ends[..3]);
		Assert.Equal(3, codec.Validate(data, 5, ends, int.MaxValue, 2, TestContext.Current.CancellationToken));
		Assert.Equal(new[] { 2, 4, 5 }, ends[..3]);

		int first = 12, second = 12;
		var batch = codec.Decode(data, ref first, 2, TestContext.Current.CancellationToken);
		Assert.Equal(1L, Assert.Single(codec.Decode(data, ref second, 1, TestContext.Current.CancellationToken).Rows)[0]);
		Assert.Equal(2L, batch.Rows[1][0]);
		Assert.Equal(5L, codec.Decode(data, ref first, 3, TestContext.Current.CancellationToken).Rows[^1][0]);
		Assert.Equal(data.Length, first);
		Assert.Equal(21, second);
	}

	[Fact]
	public void ChargesTextByUtf16LengthAndHonorsCancellation()
	{
		var codec = Single(FieldType.String);
		var data = Encode(codec, ["\U0001f600"]);
		int cost = 128 + 64 + IntPtr.Size + 32 + 4;
		Assert.Equal(1, codec.Validate(data, 1, new int[1], cost, 1, TestContext.Current.CancellationToken));
		Assert.Throws<InvalidDataException>(() => codec.Validate(data, 1, new int[1], cost - 1, 1, TestContext.Current.CancellationToken));

		var token = new CancellationToken(true);
		int offset = 12;
		Assert.Throws<OperationCanceledException>(() => codec.Validate(data, 1, new int[1], cost, 1, token));
		Assert.Throws<OperationCanceledException>(() => codec.Decode(data, ref offset, 1, token));
		Assert.Equal(12, offset);
	}
	#endregion

	#region 辅助方法
	private static ResultSchema Columns(int width) => new(Enumerable.Range(0, width)
		.Select(i => new ResultField($"c{i}", "Column", FieldType.Boolean, true, FieldRole.Detail)));

	private static SnapshotCodec Single(FieldType type) => new(new ResultSchema([
		new("value", "Value", type, false, FieldRole.Detail, type == FieldType.Decimal ? (byte)5 : null, type == FieldType.Decimal ? (byte)2 : null),
	]));

	private static byte[] Encode(SnapshotCodec codec, params ImmutableArray<object?>[] rows)
	{
		var data = new byte[SnapshotCodec.HEADER_SIZE + rows.Sum(codec.Measure)];
		data.AsSpan().Fill(0xff);
		int offset = SnapshotCodec.HEADER_SIZE;

		foreach(var row in rows)
		{
			int size = codec.Measure(row);
			codec.Write(row, data.AsSpan(offset, size));
			offset += size;
		}

		codec.WriteHeader(data, rows.Length);
		return data;
	}

	private static RecordBatch Decode(SnapshotCodec codec, byte[] data, int rows)
	{
		var ends = new int[rows];
		Assert.Equal(1, codec.Validate(data, rows, ends, int.MaxValue, rows, TestContext.Current.CancellationToken));
		Assert.Equal(rows, ends[0]);

		int offset = SnapshotCodec.HEADER_SIZE;
		var batch = codec.Decode(data, ref offset, rows, TestContext.Current.CancellationToken);
		Assert.Equal(data.Length, offset);
		return batch;
	}

	private static void Reject(SnapshotCodec codec, byte[] data, int rows = 1) =>
		Assert.Throws<InvalidDataException>(() => codec.Validate(data, rows, new int[rows], int.MaxValue, rows, TestContext.Current.CancellationToken));
	#endregion
}
