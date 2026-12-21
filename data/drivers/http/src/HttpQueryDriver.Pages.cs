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

using System.Net;
using System.Globalization;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Zongsoft.Reporting.Data.Http;

partial class HttpQueryDriver
{
	/// <summary>一次读取的页位置、版本、累计限额和排序键。只在前一页确认并关闭后发送下一次请求。</summary>
	private sealed class Pages(Binding binding, string path, long maxRows)
	{
		#region 私有变量
		private const int PAGE_BYTES = 8 * 1024 * 1024;
		private const int TOTAL_BYTES = 64 * 1024 * 1024;
		private readonly HashSet<string> _cursors = new(StringComparer.Ordinal);
		private readonly long[] _key = new long[binding.Mapping.Order.Length];
		private DatasetReader.EndInfo? _end;
		private long? _expected;
		private string? _version;
		private string? _cursor;
		private long _rows;
		private int _bytes;
		#endregion

		#region 读取方法
		internal DatasetReader CreateReader(ResultSchema schema, DatasetReader.Limits limits)
		{
			// 包括解码窗口、当前行、请求串、路径状态以及有上限的后继历史。
			long working = 384 * 1024 + (binding.Mapping.Cursor ? binding.Mapping.MaxPages * 640L : 0);

			if(limits.MaxWorkingBytes <= working)
				throw new InsufficientMemoryException(Properties.Resources.Http_Limit_Message);

			return DatasetReader.FromAsyncRows<ImmutableArray<object?>>(schema, limits.WithMaxWorkingBytes(limits.MaxWorkingBytes - working),
				this.ReadAsync, static row => row, () => _end ?? throw InvalidPage());
		}

		private async IAsyncEnumerable<ImmutableArray<object?>> ReadAsync([EnumeratorCancellation] CancellationToken cancellation)
		{
			var mapping = binding.Mapping;
			int maximum = Math.Min(mapping.MaxPages, mapping.MaxRequests);

			for(int page = 1; ; page++)
			{
				cancellation.ThrowIfCancellationRequested();

				if(page > maximum || _bytes >= TOTAL_BYTES)
					throw new InvalidDataException(Properties.Resources.Http_Limit_Message);

				// 每页只发送一次。任何传输、协议或清理错误均终止整次读取。
				using var request = this.Request(page);
				using var response = await binding.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
				int limit = Math.Min(PAGE_BYTES, TOTAL_BYTES - _bytes);
				this.Validate(response, limit);
				int expected = mapping.Cursor ? mapping.Size : this.Expected(response, page, maximum);
				int count = 0;
				var decoder = new Decoder(mapping, binding.SiteId);
				var stream = await response.Content.ReadAsStreamAsync(cancellation);

				await foreach(var row in decoder.ReadAsync(stream, limit, cancellation))
				{
					if(++count > expected || _rows >= maxRows)
						throw InvalidPage();

					this.CheckOrder(row);
					_rows++;
					yield return row;
				}

				_bytes += decoder.Bytes;
				if(response.Content.Headers.ContentLength is long length && decoder.Bytes != length)
					throw InvalidPage();

				if(mapping.Cursor)
				{
					if(decoder.Last != (decoder.Next == null))
						throw InvalidPage();
					if(decoder.Last)
						break;

					_cursor = decoder.Next;
					if(!_cursors.Add(_cursor!))
						throw InvalidPage();
				}
				else
				{
					if(expected != count)
						throw InvalidPage();
					if(_rows == _expected)
						break;
				}
			}

			cancellation.ThrowIfCancellationRequested();
			_end = new(mapping.Fixed ? _expected : null, _version);
		}
		#endregion

		#region 协议核对
		private HttpRequestMessage Request(int page)
		{
			var mapping = binding.Mapping;
			var position = mapping.Cursor ?
				FormattableString.Invariant($"size={mapping.Size}") + (_cursor == null ? string.Empty : "&cursor=" + Uri.EscapeDataString(_cursor)) :
				FormattableString.Invariant($"page={page}%7C{mapping.Size}");
			var request = new HttpRequestMessage(HttpMethod.Get, new Uri(binding.Root, path + position));

			try
			{
				request.Headers.AcceptEncoding.ParseAdd("identity");

				foreach(var (name, value) in mapping.Headers)
					request.Headers.Add(name, value);

				if(_version != null)
					request.Headers.Add(VERSION_HEADER, _version);

				return request;
			}
			catch
			{
				request.Dispose();
				throw;
			}
		}

		private void Validate(HttpResponseMessage response, int limit)
		{
			var headers = response.Content.Headers;
			var type = headers.ContentType;

			if(response.StatusCode != HttpStatusCode.OK || type == null || !string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
				type.CharSet != null && !type.CharSet.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase) ||
				headers.ContentEncoding.Any(encoding => !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase)) || headers.ContentLength > limit)
				throw new InvalidDataException(Properties.Resources.Http_Response_Message);

			if(binding.Mapping.Fixed)
			{
				var version = Header(response, VERSION_HEADER);

				if(version.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) || _version != null && version != _version)
					throw new InvalidDataException(Properties.Resources.Http_Response_Message);

				_version = version;
			}
		}

		private int Expected(HttpResponseMessage response, int page, int maximum)
		{
			var header = Header(response, "X-Pagination");
			int offset = header.IndexOf('(');

			if(offset <= 0 || !header.EndsWith(')') ||
				!long.TryParse(header.AsSpan(offset + 1, header.Length - offset - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var total))
				throw InvalidPage();

			int size = binding.Mapping.Size;
			long pages = total == 0 ? 0 : 1 + (total - 1) / size;

			if(total > maxRows || pages > maximum || page > Math.Max(1, pages) || _expected.HasValue && _expected != total ||
				header != FormattableString.Invariant($"{page}/{pages}({total})"))
				throw InvalidPage();

			_expected = total;
			return (int)Math.Min(size, total - checked((long)(page - 1) * size));
		}

		private static string Header(HttpResponseMessage response, string name)
		{
			if(response.Headers.TryGetValues(name, out var values) && values.Take(2).ToArray() is [var value] && value.Length is > 0 and <= 128)
				return value;

			throw new InvalidDataException(Properties.Resources.Http_Response_Message);
		}

		private void CheckOrder(ImmutableArray<object?> row)
		{
			int comparison = 0;

			for(int i = 0; i < _key.Length; i++)
			{
				long value = (long)row[binding.Mapping.Order[i]]!;
				if(comparison == 0)
					comparison = value.CompareTo(_key[i]);

				_key[i] = value;
			}

			if(_rows != 0 && comparison <= 0)
				throw InvalidPage();
		}

		private static InvalidDataException InvalidPage() => new(Properties.Resources.Http_Page_Message);
		#endregion
	}
}
