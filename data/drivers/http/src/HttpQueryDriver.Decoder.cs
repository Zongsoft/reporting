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

using System.Text.Json;
using System.Globalization;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Zongsoft.Reporting.Data.Http;

partial class HttpQueryDriver
{
	/// <summary>每个响应使用独立的解码状态。只在同步方法中借用字节窗口和 JSON 令牌。</summary>
	private sealed class Decoder(Mapping mapping, uint? siteId)
	{
		#region 私有变量
		private readonly Stack<Mapping.Node> _objects = new();
		private readonly HashSet<Mapping.Node> _envelope = [];
		private readonly HashSet<Mapping.Node> _fields = [];
		private Mapping.Node? _pending = mapping.Root;
		private JsonReaderState _state = new(new JsonReaderOptions { MaxDepth = 36 });
		private ImmutableArray<object?>.Builder? _row;
		private int _rowBytes;
		private bool _records;
		private bool _complete;
		#endregion

		#region 分页信息
		internal bool Last { get; private set; }
		internal string? Next { get; private set; }
		internal int Bytes { get; private set; }
		#endregion

		#region 流式读取
		internal async IAsyncEnumerable<ImmutableArray<object?>> ReadAsync(Stream stream, int limit, [EnumeratorCancellation] CancellationToken cancellation)
		{
			var buffer = new byte[16 * 1024];
			int start = 0, end = 0;
			bool eof = false;

			while(true)
			{
				cancellation.ThrowIfCancellationRequested();

				if(this.TryRead(buffer.AsSpan(start, end - start), eof, ref start, out var row))
				{
					yield return row;
					continue;
				}

				if(eof)
				{
					if(!_complete || _records || _objects.Count != 0 || _pending != null)
						throw Invalid();

					yield break;
				}

				if(start > 0)
				{
					Buffer.BlockCopy(buffer, start, buffer, 0, end - start);
					end -= start;
					start = 0;
				}

				if(end == buffer.Length)
					throw new InvalidDataException(Properties.Resources.Http_Limit_Message);

				int size = Math.Min(buffer.Length - end, limit - this.Bytes + 1);
				int read = await stream.ReadAsync(buffer.AsMemory(end, size), cancellation);
				this.Bytes += read;

				if(this.Bytes > limit)
					throw new InvalidDataException(Properties.Resources.Http_Limit_Message);

				end += read;
				eof = read == 0;
			}
		}

		private bool TryRead(ReadOnlySpan<byte> data, bool eof, ref int start, out ImmutableArray<object?> row)
		{
			var reader = new Utf8JsonReader(data, eof, _state);

			try
			{
				while(reader.Read())
				{
					if(this.Accept(ref reader, out row))
						return true;
				}

				row = default;
				return false;
			}
			catch(Exception error) when(error is JsonException or InvalidOperationException or FormatException)
			{
				throw Invalid();
			}
			finally
			{
				start += (int)reader.BytesConsumed;
				_state = reader.CurrentState;
			}
		}
		#endregion

		#region 路径匹配
		private bool Accept(ref Utf8JsonReader reader, out ImmutableArray<object?> row)
		{
			row = default;
			var seen = _records ? _fields : _envelope;

			switch(reader.TokenType)
			{
				case JsonTokenType.PropertyName:
					if(reader.ValueSpan.Length > 1024)
						throw Invalid();

					_pending = _objects.Peek().Select(reader.GetString()!);
					if(!seen.Add(_pending))
						throw Invalid();

					break;
				case JsonTokenType.StartArray:
					if(_pending?.Kind != Mapping.Node.Value.Records || _records)
						throw Invalid();

					_pending = null;
					_records = true;
					break;
				case JsonTokenType.EndArray:
					if(!_records || _row != null)
						throw Invalid();

					_records = false;
					_complete = true;
					break;
				case JsonTokenType.StartObject:
					if(_records && _row == null)
					{
						_fields.Clear();
						_rowBytes = 0;
						int size = mapping.Descriptor.Schema.Fields.Length;
						_row = ImmutableArray.CreateBuilder<object?>(size);
						_row.Count = size;
						_objects.Push(mapping.Row);
					}
					else
					{
						if(_pending?.Kind != Mapping.Node.Value.Object)
							throw Invalid();

						_objects.Push(_pending);
						_pending = null;
					}

					break;
				case JsonTokenType.EndObject:
					var node = _objects.Pop();

					foreach(var child in node.Children)
					{
						if(!seen.Contains(child))
							throw Invalid();
					}

					if(node == mapping.Row)
					{
						row = _row!.MoveToImmutable();
						_row = null;
						return true;
					}

					break;
				default:
					this.Scalar(ref reader, _pending ?? throw Invalid());
					_pending = null;
					break;
			}

			return false;
		}

		private void Scalar(ref Utf8JsonReader reader, Mapping.Node node)
		{
			switch(node.Kind)
			{
				case Mapping.Node.Value.Last:
					this.Last = reader.GetBoolean();
					break;
				case Mapping.Node.Value.Next:
					if(reader.TokenType == JsonTokenType.Null)
						break;

					if(reader.TokenType != JsonTokenType.String || reader.ValueSpan.Length > 256)
						throw Invalid();

					var token = reader.GetString()!;
					if(token.Length == 0 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '~' or '=')))
						throw Invalid();

					this.Next = token;
					break;
				case Mapping.Node.Value.Site:
					if(reader.GetUInt32() != siteId)
						throw new UnauthorizedAccessException(Properties.Resources.Http_Site_Message);

					break;
				case Mapping.Node.Value.Column:
					_rowBytes += reader.ValueSpan.Length;

					if(_rowBytes > 32 * 1024)
						throw new InvalidDataException(Properties.Resources.Http_Limit_Message);

					_row![node.Index] = Convert(ref reader, mapping.Descriptor.Schema.Fields[node.Index], node.Wire);
					break;
				default:
					throw Invalid();
			}
		}
		#endregion

		#region 标量转换
		private static object? Convert(ref Utf8JsonReader reader, ResultField field, string? wire)
		{
			if(reader.TokenType == JsonTokenType.Null)
				return field.Nullable ? null : throw Invalid();

			return field.Type switch
			{
				FieldType.String when reader.TokenType == JsonTokenType.String => reader.GetString(),
				FieldType.Int64 when wire == "uint16" => (long)reader.GetUInt16(),
				FieldType.Int64 when wire == "uint32" => (long)reader.GetUInt32(),
				FieldType.Int64 => reader.GetInt64(),
				FieldType.Decimal => Decimal(ref reader),
				FieldType.Boolean => reader.GetBoolean(),
				FieldType.Date when DateOnly.TryParseExact(reader.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date,
				FieldType.Instant when reader.GetString() is string text && HasOffset(text) &&
					DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant) => instant,
				_ => throw Invalid(),
			};
		}

		private static bool HasOffset(string text) => text.EndsWith('Z') || text.Length >= 25 && text[^6] is '+' or '-';

		// 拒绝指数和超精度输入，避免 JSON 数字转换为 Decimal 时发生静默舍入。
		private static decimal Decimal(ref Utf8JsonReader reader)
		{
			var bytes = reader.ValueSpan;
			int start = bytes.StartsWith("-"u8) ? 1 : 0;

			if(bytes[start..].StartsWith("0."u8))
				start++;

			if(bytes.ContainsAny((byte)'e', (byte)'E') || bytes.Length - start - (bytes.Contains((byte)'.') ? 1 : 0) > 28)
				throw Invalid();

			return reader.GetDecimal();
		}

		private static InvalidDataException Invalid() => new(Properties.Resources.Http_Record_Message);
		#endregion
	}
}
