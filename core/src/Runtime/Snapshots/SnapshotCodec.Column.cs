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

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Runtime.Snapshots;

partial class SnapshotCodec
{
	#region 读取游标
	private ref struct Source(ReadOnlySpan<byte> content, int offset)
	{
		private readonly ReadOnlySpan<byte> _content = content;
		public int Offset { get; private set; } = offset;

		public ReadOnlySpan<byte> Take(int count)
		{
			if((uint)count > (uint)(_content.Length - this.Offset))
				throw InvalidContent(this.Offset);

			var result = _content.Slice(this.Offset, count);
			this.Offset += count;
			return result;
		}
	}
	#endregion

	#region 字段编解码
	private readonly struct Column
	{
		private static readonly UTF8Encoding _utf8 = new(false, true);
		private static readonly object _true = true;
		private static readonly object _false = false;
		private readonly int _size;

		public readonly ResultField Field;

		public Column(ResultField field)
		{
			this.Field = field;
			_size = field.Type switch
			{
				FieldType.String => 0,
				FieldType.Int64 => 8,
				FieldType.Decimal => 16,
				FieldType.Boolean => 1,
				FieldType.Date => 4,
				FieldType.Instant => 10,
				_ => throw new ArgumentException(string.Format(Properties.Resources.Schema_InvalidField_Message, field.Name), nameof(field)),
			};
		}

		public int Measure(object value) => _size != 0 ? _size : checked(4 + _utf8.GetByteCount((string)value));

		public int Write(object value, Span<byte> buffer)
		{
			if(buffer.Length < (_size == 0 ? sizeof(int) : _size))
				throw new ArgumentException(Properties.Resources.Snapshot_LimitExceeded_Message, nameof(buffer));

			switch(this.Field.Type)
			{
				case FieldType.String:
					int length = _utf8.GetBytes(((string)value).AsSpan(), buffer[4..]);
					BinaryPrimitives.WriteInt32LittleEndian(buffer, length);
					return 4 + length;
				case FieldType.Int64:
					BinaryPrimitives.WriteInt64LittleEndian(buffer, (long)value);
					break;
				case FieldType.Decimal:
					Span<int> bits = stackalloc int[4];
					decimal.GetBits((decimal)value, bits);

					for(int i = 0; i < 4; i++)
						BinaryPrimitives.WriteInt32LittleEndian(buffer[(4 * i)..], bits[i]);

					break;
				case FieldType.Boolean:
					buffer[0] = (bool)value ? (byte)1 : (byte)0;
					break;
				case FieldType.Date:
					BinaryPrimitives.WriteInt32LittleEndian(buffer, ((DateOnly)value).DayNumber);
					break;
				case FieldType.Instant:
					var instant = (DateTimeOffset)value;
					BinaryPrimitives.WriteInt64LittleEndian(buffer, instant.Ticks);
					BinaryPrimitives.WriteInt16LittleEndian(buffer[8..], checked((short)(instant.Offset.Ticks / TimeSpan.TicksPerMinute)));
					break;
				default:
					throw new InvalidOperationException();
			}

			return _size;
		}

		public object? Read(ref Source source, bool materialize, out int cost)
		{
			cost = VALUE_OVERHEAD;
			var buffer = source.Take(_size);

			switch(this.Field.Type)
			{
				case FieldType.String:
					var text = source.Take(BinaryPrimitives.ReadInt32LittleEndian(source.Take(4)));

					if(materialize)
						return _utf8.GetString(text);

					cost = GetStringSize(_utf8.GetCharCount(text));
					return null;
				case FieldType.Int64:
					long integer = BinaryPrimitives.ReadInt64LittleEndian(buffer);
					return materialize ? integer : null;
				case FieldType.Decimal:
					Span<int> bits = stackalloc int[4];

					for(int i = 0; i < 4; i++)
						bits[i] = BinaryPrimitives.ReadInt32LittleEndian(buffer[(i * 4)..]);

					var number = new decimal(bits);
					if(!ScalarValue.Fits(number, this.Field.Precision!.Value, this.Field.Scale!.Value))
						throw InvalidContent(source.Offset - _size);

					return materialize ? number : null;
				case FieldType.Boolean:
					if(buffer[0] > 1)
						throw InvalidContent(source.Offset - _size);

					cost = 0;
					return materialize ? (buffer[0] == 0 ? _false : _true) : null;
				case FieldType.Date:
					var date = DateOnly.FromDayNumber(BinaryPrimitives.ReadInt32LittleEndian(buffer));
					return materialize ? date : null;
				case FieldType.Instant:
					long ticks = BinaryPrimitives.ReadInt64LittleEndian(buffer);
					int minutes = BinaryPrimitives.ReadInt16LittleEndian(buffer[8..]);
					var instant = new DateTimeOffset(ticks, TimeSpan.FromMinutes(minutes));
					return materialize ? instant : null;
				default:
					throw InvalidContent(source.Offset - _size);
			}
		}
	}
	#endregion
}
