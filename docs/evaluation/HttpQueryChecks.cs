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

#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:package Zongsoft.Core@8.6.1
#:package Zongsoft.Web@8.2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

using Zongsoft.Data;
using Zongsoft.Web.Http;

// 只在本机回环地址上验证分页、逐行解码及失败边界。数据和版本扩展均为实验夹具。
var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
await using var app = builder.Build();
var endpoint = new Endpoint();
app.MapGet("/Discussions/Forums", endpoint.GetAsync);
await app.StartAsync();

try
{
	using var client = new HttpClient(new SocketsHttpHandler
	{
		AllowAutoRedirect = false, UseProxy = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None
	}) { BaseAddress = new Uri(app.Urls.Single()), Timeout = Timeout.InfiniteTimeSpan };
	using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
	await CheckAsync(client, endpoint, stop.Token);
}
finally
{
	await app.StopAsync();
}

static async Task CheckAsync(HttpClient client, Endpoint endpoint, CancellationToken cancellation)
{
	if(!Paging.TryParse("1/3(5)", out var paging))
		throw new InvalidOperationException();

	Console.WriteLine($"Paging.TryParse 1/3(5) => Size={paging.Size}, Count={paging.Count}");
	var page = Paging.First(2);
	page.Total = 0;
	var headers = new HeaderDictionary();
	Console.WriteLine($"SetPagination empty => {headers.SetPagination(page)}");

	await Check("normal", 3, 5);
	await Check("stream", 3, 5);
	await Check("wide", 3, 5);
	await Check("aggregate-bytes", 2, 2, "bytes", maxBytes: 140);
	await Check("limited-budget", 3, 4, "requests", maxRequests: 3);
	await Check("empty", 1, 0);
	await Check("limited", 4, 5);
	await Check("unversioned", 1, 0, "version");
	await Check("live", 3, 5, live: true);
	await Check("live-drift", 3, 5, live: true);
	await Check("change", 2, 2, "version");
	await Check("changed-total", 2, 2, "pagination");
	await Check("missing-header", 1, 0, "pagination");
	await Check("wrong-order", 2, 2, "order");
	await Check("wrong-site", 1, 0, "site");
	await Check("short", 1, 1, "count");
	await Check("duplicate", 1, 0, "field");
	await Check("long", 1, 0, "window");
	await Check("malformed", 1, 1, "json");
	await Check("trailing", 3, 5, "json");
	await Check("too-many-requests", 2, 4, "requests", maxRequests: 2);
	await Check("too-many-bytes", 1, 0, "bytes", maxBytes: 24);
	await Check("break", 1, 1, early: true);
	await Check("cancel", 1, 1, "cancelled");

	async Task Check(string scenario, int requests, int rows, string? error = null, bool live = false,
		int maxRequests = 5, int maxBytes = 4096, bool early = false)
	{
		endpoint.Reset(scenario);
		var reader = new Pages(client, live, maxRequests, maxBytes, scenario == "wide" ? 96 : 1);
		var values = new List<int>();
		string? failure = null;
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);

		try
		{
			await foreach(var item in reader.ReadAsync(stop.Token))
			{
				values.Add(item.Id);
				if(scenario == "stream" && item.Id == 1)
					endpoint.Resume();
				if(scenario == "live-drift" && item.Id == 3 && item.Name != "Updated")
					throw new InvalidOperationException();

				if(item.Id == 1 && item.Name != "讨论😀")
					throw new InvalidOperationException();

				if(early)
					break;

				if(scenario == "cancel")
					stop.Cancel();
			}
		}
		catch(InvalidDataException ex) { failure = ex.Message; }
		catch(JsonException) { failure = "json"; }
		catch(OperationCanceledException) when(scenario == "cancel" && !cancellation.IsCancellationRequested) { failure = "cancelled"; }

		if(failure != error || endpoint.Requests != requests || !values.SequenceEqual(Enumerable.Range(1, rows)) ||
		   reader.Ended != (error == null && !early) || (reader.Ended && !live && reader.Version != "R7") ||
		   (live && reader.Version != null))
			throw new InvalidOperationException($"{scenario}: {failure}, {endpoint.Requests}, [{string.Join(',', values)}], {reader.Ended}");

		Console.WriteLine($"{scenario,-18} requests={requests} rows={rows} complete={reader.Ended} {failure}");
	}
}

// 复用框架分页响应构造方法。Kestrel 写入模拟数据，不访问 Discussions 数据库。
file sealed class Endpoint
{
	#region 成员字段
	private string _scenario = "";
	private int _requests;
	private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
	#endregion

	#region 公共成员
	public int Requests => Volatile.Read(ref _requests);

	public void Resume() => _resume.TrySetResult();

	public void Reset(string scenario)
	{
		_scenario = scenario;
		Interlocked.Exchange(ref _requests, 0);
	}

	public async Task GetAsync(HttpContext context)
	{
		var n = Interlocked.Increment(ref _requests);
		var scenario = _scenario;
		var request = context.Request;
		var response = context.Response;
		var page = Paging.Parse(request.Query["page"].ToString());
		var index = page.Index;
		var versioned = scenario is not ("unversioned" or "live" or "live-drift");

		if(page.Size != 2 || request.Query["sort"] != "ForumId" ||
		   request.Headers[Headers.DataSchema] != "SiteId,ForumId,GroupId,Name" ||
		   request.Headers[Headers.JsonBehaviors] != "casing:camel" ||
		   (index > 1 && versioned && request.Headers["X-Result-Version"] != "R7"))
			throw new InvalidOperationException();

		if((scenario is "limited" or "limited-budget") && n == 2 && index == 2)
		{
			response.StatusCode = 429;
			response.Headers.RetryAfter = "0";
			return;
		}

		if(versioned)
			response.Headers["X-Result-Version"] = scenario == "change" && index == 2 ? "R8" : "R7";

		page.Total = scenario == "empty" ? 0 : scenario == "changed-total" && index == 2 ? 6 : 5;
		var rows = Enumerable.Range((index - 1) * 2 + 1, index == 3 || scenario == "short" ? 1 : 2).Select(i => new
		{
			siteId = scenario == "wrong-site" ? 18 : 17,
			forumId = scenario == "wrong-order" && i == 3 ? 2 : i,
			groupId = 1,
			name = i == 1 ? "讨论😀" : scenario == "live-drift" && i == 3 ? "Updated" : "Forum"
		}).ToArray();

		var controller = new Controller { ControllerContext = new ControllerContext { HttpContext = context } };
		var result = (OkObjectResult)Zongsoft.Web.WebUtility.Paginate(controller, page, rows);

		if(scenario == "missing-header")
			response.Headers.Remove(Headers.Pagination);

		var body = JsonSerializer.Serialize(result.Value, JsonOptions);
		body = scenario switch
		{
			"long" => "[{\"name\":\"" + new string('a', 200) + "\"}]",
			"malformed" => body[..(body.IndexOf("},{", StringComparison.Ordinal) + 2)],
			"duplicate" => body.Replace("\"name\":", "\"name\":\"A\",\"na\\u006de\":"),
			"trailing" when index == 3 => body + "{}",
			_ => body,
		};

		response.ContentType = "application/json; charset=utf-8";
		if(scenario == "stream" && index == 1)
		{
			// 客户端交出首行才允许服务端继续写第二行。整页缓冲会在此超时。
			int split = body.IndexOf("},{", StringComparison.Ordinal) + 1;
			await response.WriteAsync(body[..split], context.RequestAborted);
			await response.Body.FlushAsync(context.RequestAborted);
			await _resume.Task.WaitAsync(TimeSpan.FromSeconds(5), context.RequestAborted);
			body = body[split..];
		}

		await response.WriteAsync(body, context.RequestAborted);
	}
	#endregion

	#region 私有成员
	private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
	private sealed class Controller : ControllerBase { }
	#endregion
}

// 只实现样本用到的定长页和一次 429 重试。Ended 表示来源已验证，不能替代 DatasetReader.Completion。
file sealed class Pages(HttpClient client, bool live, int maxRequests, int maxBytes, int blockSize)
{
	#region 公共属性
	public bool Ended { get; private set; }
	public string? Version { get; private set; }
	#endregion

	#region 公共方法
	public async IAsyncEnumerable<Forum> ReadAsync([EnumeratorCancellation] CancellationToken cancellation)
	{
		int index = 1, attempts = 0, retries = 0, last = 0, count = 0;
		long? total = null;
		string? version = null;
		var decoder = new Decoder(maxBytes, blockSize);

		while(true)
		{
			cancellation.ThrowIfCancellationRequested();
			if(++attempts > maxRequests)
				throw new InvalidDataException("requests");

			using var request = new HttpRequestMessage(HttpMethod.Get, $"/Discussions/Forums?page={index}%7C2&sort=ForumId");
			request.Headers.Add(Headers.DataSchema, "SiteId,ForumId,GroupId,Name");
			request.Headers.Add(Headers.JsonBehaviors, "casing:camel");

			if(version != null)
				request.Headers.Add("X-Result-Version", version);

			using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);

			if(response.StatusCode == HttpStatusCode.TooManyRequests && !live && retries++ == 0 &&
			   response.Headers.RetryAfter?.Delta == TimeSpan.Zero)
				continue;

			if(response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentType?.MediaType != "application/json")
				throw new InvalidDataException("response");

			if(!live)
			{
				var current = Header(response, "X-Result-Version", "version");
				if(current.Length is 0 or > 32 || (version != null && current != version))
					throw new InvalidDataException("version");

				version = current;
			}

			var size = Parse(Header(response, Headers.Pagination, "pagination"), index, ref total);
			int received = 0;
			await using var stream = await response.Content.ReadAsStreamAsync(cancellation);

			await foreach(var row in decoder.ReadAsync(stream, cancellation))
			{
				if(row.Site != 17)
					throw new InvalidDataException("site");
				if(row.Id <= last)
					throw new InvalidDataException("order");
				if(++received > size)
					throw new InvalidDataException("count");

				last = row.Id;
				count++;
				yield return row;
			}

			if(received != size)
				throw new InvalidDataException("count");

			if(count == total)
				break;

			index++;
		}

		cancellation.ThrowIfCancellationRequested();
		Version = version;
		Ended = true;
	}
	#endregion

	#region 私有方法
	private static string Header(HttpResponseMessage response, string name, string error)
	{
		if(response.Headers.TryGetValues(name, out var values) && values.Take(2).ToArray() is [var value])
			return value;

		throw new InvalidDataException(error);
	}

	private static int Parse(string header, int index, ref long? total)
	{
		// 夹具预先约定每页两行、总数至多 10 行。比较完整的规范响应头，防止解析时丢失页大小。
		int position = header.IndexOf('(');
		if(position <= 0 || !header.EndsWith(')') ||
		   !long.TryParse(header.AsSpan(position + 1, header.Length - position - 2),
			NumberStyles.None, CultureInfo.InvariantCulture, out long rows) || rows > 10 ||
		   (total.HasValue && total.Value != rows) || header != $"{index}/{(rows + 1) / 2}({rows})")
			throw new InvalidDataException("pagination");

		total = rows;
		return (int)Math.Min(2, rows - (index - 1) * 2);
	}
	#endregion
}

file readonly struct Forum(uint site, ushort id, ushort group, string name)
{
	public uint Site { get; } = site;
	public ushort Id { get; } = id;
	public ushort Group { get; } = group;
	public string Name { get; } = name;
}

// 保留未消耗字节和 JsonReaderState，不保留整页。默认每次仅请求 1 字节，另验证同一窗口跨多行。
file sealed class Decoder(int maxBytes, int blockSize)
{
	#region 成员字段
	private readonly byte[] _buffer = new byte[96];
	private JsonReaderState _state;
	private int _length, _bytes, _field, _seen;
	private bool _array, _object, _ended;
	private uint _site;
	private ushort _id, _group;
	private string? _name;
	#endregion

	#region 公共方法
	public async IAsyncEnumerable<Forum> ReadAsync(Stream stream, [EnumeratorCancellation] CancellationToken cancellation)
	{
		_state = new JsonReaderState(new JsonReaderOptions { MaxDepth = 2 });
		_length = 0;
		_array = _object = _ended = false;
		bool eof = false;

		while(true)
		{
			cancellation.ThrowIfCancellationRequested();
			if(this.TryRead(eof, out var row))
			{
				yield return row;
				continue;
			}

			if(eof)
			{
				if(!_ended || _length > 0)
					throw new InvalidDataException("json");

				yield break;
			}

			if(_length == _buffer.Length)
				throw new InvalidDataException("window");

			int capacity = Math.Min(_buffer.Length - _length, Math.Min(blockSize, maxBytes - _bytes + 1));
			int read = await stream.ReadAsync(_buffer.AsMemory(_length, capacity), cancellation);
			if((_bytes += read) > maxBytes)
				throw new InvalidDataException("bytes");

			eof = read == 0;
			_length += read;
		}
	}
	#endregion

	#region 私有方法
	private bool TryRead(bool eof, out Forum row)
	{
		row = default;
		var reader = new Utf8JsonReader(_buffer.AsSpan(0, _length), eof, _state);
		bool found = false;

		while(!found && reader.Read())
		{
			switch(reader.TokenType)
			{
				case JsonTokenType.StartArray when !_array:
					_array = true;
					break;
				case JsonTokenType.StartObject when _array && !_object:
					_object = true;
					_seen = _field = 0;
					break;
				case JsonTokenType.PropertyName when _object:
					_field = reader.ValueTextEquals("siteId"u8) ? 1 :
						reader.ValueTextEquals("forumId"u8) ? 2 :
						reader.ValueTextEquals("groupId"u8) ? 4 :
						reader.ValueTextEquals("name"u8) ? 8 : 0;

					if(_field == 0 || (_seen & _field) != 0)
						throw new InvalidDataException("field");

					_seen |= _field;
					break;
				case JsonTokenType.Number when _object && _field == 1 && reader.TryGetUInt32(out _site):
				case JsonTokenType.Number when _object && _field == 2 && reader.TryGetUInt16(out _id):
				case JsonTokenType.Number when _object && _field == 4 && reader.TryGetUInt16(out _group):
					_field = 0;
					break;
				case JsonTokenType.String when _object && _field == 8:
					_name = reader.GetString();
					_field = 0;
					break;
				case JsonTokenType.EndObject when _object && _seen == 15 && _name != null:
					row = new Forum(_site, _id, _group, _name);
					_name = null;
					_object = false;
					found = true;
					break;
				case JsonTokenType.EndArray when _array && !_object:
					_ended = true;
					break;
				default:
					throw new InvalidDataException("field");
			}
		}

		int consumed = checked((int)reader.BytesConsumed);
		_state = reader.CurrentState;
		_length -= consumed;
		_buffer.AsSpan(consumed, _length).CopyTo(_buffer);
		return found;
	}
	#endregion
}
