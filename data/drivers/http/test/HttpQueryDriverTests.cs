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
using System.Text;
using System.Net.Http.Headers;

using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Data.Http;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Data.Http.Tests;

public class HttpQueryDriverTests
{
	#region 测试数据
	private const string FIRST = """{"store":{"id":1},"amount":12.34}""";
	private const string SECOND = """{"amount":25.62,"store":{"id":2}}""";
	private static readonly QueryCatalog.Source _source = new(new("catalog/sales", 7), "orders", "http", "1");
	private static Stream Sample(string name) => typeof(HttpQueryDriverTests).Assembly.GetManifestResourceStream(name)!;

	private static HttpQueryDriver.Mapping Load(string name = "TargetsCursor.httpx", Func<string, string>? change = null)
	{
		using var stream = Sample(name);
		using var reader = new StreamReader(stream);
		var text = reader.ReadToEnd();
		using var input = new MemoryStream(Encoding.UTF8.GetBytes(change?.Invoke(text) ?? text));
		var mappings = HttpQueryDriver.Mapping.Load(input);
		Assert.True(input.CanRead);
		return Assert.Single(mappings);
	}

	private static ReportPlan Compile(HttpQueryDriver.Binding binding, ReportDefinition? definition = null)
	{
		var catalog = new QueryCatalog([binding.Entry]);
		if(definition == null)
		{
			var builder = ReportDefinition.CreateBuilder("daily", "Daily report", "en-US", ReportDefinition.CurrentVersion);
			builder.Sections.Add(new("main", new(100, 100), new(50, [
				new ComponentDefinition.TextBox("title", new(0, 0, 10, 10), new ReportValue<string>.Literal("")),
			])));
			builder.Sources.Add(new("db", "http", _source.Key.Reference));
			builder.Datasets.Add(new("targets", new DatasetBinding.Query("db", binding.Entry.Request), binding.Entry.Descriptor.Schema));
			definition = builder.Build();
		}

		var result = ReportCompiler.Compile(definition, new(catalog.Resolve(definition, TestContext.Current.CancellationToken)), TestContext.Current.CancellationToken);
		Assert.True(result.Succeeded);
		return result.Plan;
	}

	private static ReportExecutor.Input Input(HttpQueryDriver.Binding binding, Dictionary<string, object?>? parameters = null, bool allowed = true) =>
		new(parameters: parameters)
		{
			Host = new(new([binding.Entry]), [new(new HttpQueryDriver([binding]), "1")],
				(_, _, _) => ValueTask.FromResult(allowed), (_, rule, _) => ValueTask.FromResult(new SharedDatasetBinder.HostValue(rule, "A & B/1+%"))),
			Limits = new() { BatchRows = 1 },
		};

	private sealed class Probe(HttpQueryDriver driver, Func<DatasetReader, CancellationToken, ValueTask>? inspect = null) : IQueryDriver
	{
		public string Name => driver.Name;
		public DatasetReader? Reader { get; private set; }
		public void Validate(QueryContext context) => driver.Validate(context);

		public async ValueTask<DatasetReader> OpenAsync(QueryContext context, DatasetReader.Limits limits, CancellationToken cancellation = default)
		{
			this.Reader = await driver.OpenAsync(context, limits, cancellation);

			if(inspect != null)
			{
				try
				{
					await inspect(this.Reader, cancellation);
				}
				catch
				{
					await this.Reader.DisposeAsync();
					throw;
				}
			}

			return this.Reader;
		}

		internal ReportExecutor.Input Input(HttpQueryDriver.Binding binding, long maxRows) => new()
		{
			Host = new(new([binding.Entry]), [new(this, "1")], (_, _, _) => ValueTask.FromResult(true)),
			Limits = new() { BatchRows = 1, MaxRows = maxRows, BatchBytes = 1024 },
		};
	}
	#endregion

	#region 端到端
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task NamedAndSharedCommandsUseTwoFixedPagesAndPreserveLocalSchema(bool shared)
	{
		var token = TestContext.Current.CancellationToken;
		var mapping = Load("Targets.httpx");
		Assert.Equal("Sales.Targets.Daily", mapping.QualifiedName);
		await using var stream = Sample(shared ? "targets-shared.rptj" : "targets.rptj");
		var read = await ReportDefinitionReader.ReadAsync(stream, token);
		Assert.True(read.Succeeded);

		var transport = new Transport((request, page) =>
		{
			Assert.Equal(HttpMethod.Get, request.Method);
			Assert.Equal($"/api/v1/daily-targets?area=A%20%26%20B%2F1%2B%25&day=2026-12-16&sort=storeId&page={page}%7C50", request.RequestUri!.PathAndQuery);
			Assert.Equal(page > 1, request.Headers.Contains("X-Result-Version"));

			if(page > 1)
				Assert.Equal("R7", Assert.Single(request.Headers.GetValues("X-Result-Version")));

			var items = string.Join(',', Enumerable.Range(page == 1 ? 1 : 51, page == 1 ? 50 : 1)
				.Select(id => "{\"amount\":123.45,\"store\":{\"id\":" + id + "}}"));
			return new("{\"result\":{\"items\":[" + items + "]}}", $"{page}/2(51)");
		});
		using var client = transport.CreateClient();
		var parameters = new Dictionary<string, object?> { ["businessDay"] = new DateOnly(2026, 12, 16) };
		HttpQueryDriver.Binding binding;

		if(shared)
		{
			var definition = SharedDatasetDefinition.CreateBuilder("targets", "Targets", mapping.Descriptor.Schema)
				.From("catalog/sales", "http", new QueryRequest.Command(mapping.QualifiedName))
				.Map("date", new("day", FieldType.Date, false)).Omit("channel").FromHost("region", "salesRegion").Build();
			var rule = new SharedDatasetBinder.HostRule("salesRegion", 4, new("region", FieldType.String, false, length: 32));
			Assert.True(SharedDatasetBinder.TryCreate(definition, mapping.Descriptor, [rule], out var binder, out _));
			binding = new(mapping, _source, "shared", client, new("sales/daily-targets", 2), binder, Checksum.Compute("SHA256", "approved"u8));
		}
		else
		{
			binding = new(mapping, _source, "query", client);
			parameters.Add("area", "A & B/1+%");
		}

		var plan = Compile(binding, read.Definition);
		Assert.Equal(0, transport.Requests);
		await using var result = await ReportExecutor.ExecuteAsync(plan, Input(binding, parameters), token);
		Assert.Equal(2, transport.Requests);
		Assert.Equal(2, transport.Closed);
		Assert.Equal(51, Assert.Single(result.Results).RowCount);
		var batches = await result.ReadAsync("targets", token).ToArrayAsync(token);
		Assert.Equal(Enumerable.Range(1, 51).Select(i => (long)i), batches.Select(batch => (long)Assert.Single(batch.Rows)[0]!));
		Assert.Equal("销售目标", batches[0].Schema.Fields[1].Label);
		Assert.Equal(123.45m, batches[0].Rows[0][1]);
	}

	[Fact]
	public async Task CursorPagesCommitOnlyAfterValidatedLastAndEof()
	{
		var token = TestContext.Current.CancellationToken;
		var transport = new Transport((request, page) =>
		{
			Assert.Equal("/api/v1/by-cursor?sort=storeId&size=2" + (page > 1 ? "&cursor=c2" : ""), request.RequestUri!.PathAndQuery);
			return page == 1 ? new($$"""{"items":[{{FIRST}}],"last":false,"next":"c2"}""") :
				new($$"""{"last":true,"next":null,"items":[{{SECOND}}]}""");
		});
		using var client = transport.CreateClient();
		var binding = new HttpQueryDriver.Binding(Load(), _source, "Q1", client);
		await using var result = await ReportExecutor.ExecuteAsync(Compile(binding), Input(binding), token);
		Assert.Equal(2, transport.Closed);
		Assert.Equal(2, Assert.Single(result.Results).RowCount);
	}

	[Fact]
	public async Task EmptyNumberedPageCompletesWithZeroRowsAndFixedVersion()
	{
		var token = TestContext.Current.CancellationToken;
		var transport = new Transport((_, _) => new("""{"items":[]}""", "1/0(0)"));
		using var client = transport.CreateClient();
		var mapping = Load(change: xml => xml.Replace("type=\"cursor\"", "type=\"zongsoft\""));
		var binding = new HttpQueryDriver.Binding(mapping, _source, "Q1", client);
		var probe = new Probe(new([binding]));
		await using var result = await ReportExecutor.ExecuteAsync(Compile(binding), probe.Input(binding, 0), token);
		Assert.Empty((await result.ReadAsync("targets", token).SingleAsync(token)).Rows);
		Assert.True(probe.Reader!.TryGetCompletion(out var completion));
		Assert.Equal(0, completion.ExpectedRows);
		Assert.Equal("R7", completion.Version);
		Assert.Equal(1, transport.Closed);
	}

	[Fact]
	public async Task LiveRootArrayChecksTheSiteAndKeepsInternalColumnsPrivate()
	{
		var token = TestContext.Current.CancellationToken;
		var mapping = Load("Forums.httpx");
		var transport = new Transport((_, _) => new("""[{"forumId":1,"siteId":17,"groupId":2,"name":"讨论😀"}]""", "1/1(1)", null));
		using var client = transport.CreateClient();
		Assert.Throws<ArgumentException>(() => new HttpQueryDriver.Binding(mapping, _source, "Q1", client, siteId: 17));
		var good = new HttpQueryDriver.Binding(mapping, _source, "Q1", client, siteId: 17, allowLive: true);
		var wrong = new HttpQueryDriver.Binding(mapping, _source, "Q1", client, siteId: 18, allowLive: true);
		var plan = Compile(good);
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ReportExecutor.ExecuteAsync(plan, Input(wrong), token).AsTask());
		await using var result = await ReportExecutor.ExecuteAsync(plan, Input(good), token);
		var row = Assert.Single((await result.ReadAsync("targets", token).SingleAsync(token)).Rows);
		Assert.Equal([1L, 2L, "讨论😀"], row);
		Assert.Equal(2, transport.Closed);
	}
	#endregion

	#region 失败边界
	[Theory]
	[InlineData("maxPages")]
	[InlineData("maxRequests")]
	public async Task CursorBudgetStopsBeforeSendingAnotherRequest(string limit)
	{
		var token = TestContext.Current.CancellationToken;
		var transport = new Transport((_, _) => new($$"""{"items":[{{FIRST}}],"next":"c2","last":false}"""));
		using var client = transport.CreateClient();
		var mapping = Load(change: xml => xml.Replace(limit + "=\"40\"", limit + "=\"1\""));
		var binding = new HttpQueryDriver.Binding(mapping, _source, "Q1", client);
		await Assert.ThrowsAsync<InvalidDataException>(() => ReportExecutor.ExecuteAsync(Compile(binding), Input(binding), token).AsTask());
		Assert.Equal(1, transport.Requests);
		Assert.Equal(1, transport.Closed);
	}

	[Theory]
	[InlineData("version")]
	[InlineData("cursor")]
	[InlineData("truncated")]
	[InlineData("trailing")]
	[InlineData("key")]
	[InlineData("missing")]
	[InlineData("duplicate")]
	[InlineData("status")]
	[InlineData("overlong")]
	public async Task RejectsInvalidSecondPageAndNeverReplaysDeliveredRows(string failure)
	{
		var token = TestContext.Current.CancellationToken;
		var transport = new Transport((_, page) =>
		{
			if(page == 1)
				return new($$"""{"items":[{{FIRST}}],"next":"c2","last":false}""");

			var last = $$"""{"items":[{{SECOND}}],"next":null,"last":true}""";
			return failure switch
			{
				"version" => new(last, version: "R8"),
				"cursor" => new($$"""{"items":[{{SECOND}}],"next":"c2","last":false}"""),
				"truncated" => new(last[..^1]),
				"trailing" => new(last + "{}"),
				"key" => new(last.Replace(SECOND, FIRST)),
				"missing" => new(last.Replace("\"next\":null,", "")),
				"duplicate" => new(last.Replace("\"amount\":", "\"am\\u006funt\":0,\"amount\":")),
				"status" => new(last) { StatusCode = HttpStatusCode.TooManyRequests },
				"overlong" => new(last.Replace("25.62", new string('1', 18000))),
				_ => throw new InvalidOperationException(),
			};
		});
		using var client = transport.CreateClient();
		var binding = new HttpQueryDriver.Binding(Load(), _source, "Q1", client);
		await Assert.ThrowsAsync<InvalidDataException>(() => ReportExecutor.ExecuteAsync(Compile(binding), Input(binding), token).AsTask());
		Assert.Equal(2, transport.Requests);
		Assert.Equal(2, transport.Closed);
	}

	[Theory]
	[InlineData("1/1(1)", "[]")]
	[InlineData("1/0(0)", "[{}]")]
	[InlineData("2/2(3)", "[]")]
	[InlineData("1/2(1)", "[]")]
	[InlineData(null, "[]")]
	public async Task PageTotalsMustMatchTheHeaderAndTheCompleteBody(string? header, string items)
	{
		var token = TestContext.Current.CancellationToken;
		var transport = new Transport((_, _) => new(items, header, null));
		using var client = transport.CreateClient();
		var binding = new HttpQueryDriver.Binding(Load("Forums.httpx"), _source, "live", client, 17, true);
		await Assert.ThrowsAsync<InvalidDataException>(() => ReportExecutor.ExecuteAsync(Compile(binding), Input(binding), token).AsTask());
		Assert.Equal(1, transport.Closed);
	}

	[Fact]
	public async Task ChangingAnApprovedPathOrRevokingAccessStopsBeforeSend()
	{
		var token = TestContext.Current.CancellationToken;
		var transport = new Transport((_, _) => throw new InvalidOperationException());
		using var client = transport.CreateClient();
		var original = new HttpQueryDriver.Binding(Load(), _source, "Q1", client);
		var changed = new HttpQueryDriver.Binding(Load(change: xml => xml.Replace("v1/by-cursor", "v2/by-cursor")), _source, "Q1", client);
		var plan = Compile(original);
		await Assert.ThrowsAsync<InvalidOperationException>(() => ReportExecutor.ExecuteAsync(plan, Input(changed), token).AsTask());
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ReportExecutor.ExecuteAsync(plan, Input(original, allowed: false), token).AsTask());
		Assert.Equal(0, transport.Requests);
	}

	[Fact]
	public async Task ReaderStopsMidPageWithoutFetchingOrBufferingTheRest()
	{
		var token = TestContext.Current.CancellationToken;
		var transport = new Transport((_, _) => new($$"""{"items":[{{FIRST}},"""));
		using var client = transport.CreateClient();
		var mapping = Load();
		var binding = new HttpQueryDriver.Binding(mapping, _source, "Q1", client);
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
		var probe = new Probe(new([binding]), async (reader, cancellation) =>
		{
			await using var iterator = reader.ReadAsync(cancellation).GetAsyncEnumerator(cancellation);
			Assert.True(await iterator.MoveNextAsync());
			Assert.Equal(0, transport.Closed);
			stop.Cancel();
			await iterator.MoveNextAsync();
		});

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			ReportExecutor.ExecuteAsync(Compile(binding), probe.Input(binding, 10), stop.Token).AsTask());
		Assert.False(probe.Reader!.TryGetCompletion(out _));
		Assert.Equal(1, transport.Closed);
	}

	[Theory]
	[InlineData("v1/daily-targets", "https://example.com/other")]
	[InlineData("v1/daily-targets", "../other")]
	[InlineData("name=\"area\"", "name=\"page\"")]
	[InlineData("name=\"area\"", "name=\"DAY\"")]
	[InlineData("parameter=\"date\"", "parameter=\"date\" value=\"both\"")]
	[InlineData("length=\"64\"", "nullable=\"true\"")]
	[InlineData("path=\"/amount\"", "path=\"/store\"")]
	[InlineData("path=\"/amount\"", "path=\"/store/id\"")]
	[InlineData("type=\"zongsoft\"", "type=\"unknown\"")]
	[InlineData("X-Result-Version", "Authorization")]
	[InlineData("<schema ", "<!DOCTYPE schema><schema ")]
	[InlineData("xmlns=\"http://schemas.zongsoft.com/reporting/http\"", "xmlns=\"other\"")]
	public void InvalidMappingsCannotBeApproved(string find, string replacement) =>
		Assert.Throws<InvalidDataException>(() => Load("Targets.httpx", xml => xml.Replace(find, replacement)));
	#endregion

	#region 测试传输
	private sealed class Transport(Func<HttpRequestMessage, int, Page> respond) : HttpMessageHandler
	{
		private Page? _page;
		public int Requests { get; private set; }
		public int Closed => this.Requests - (_page is { Closed: false } ? 1 : 0);
		public HttpClient CreateClient() => new(this) { BaseAddress = new Uri("https://example.com/api/") };

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();
			Assert.Equal(this.Requests, this.Closed);
			_page = respond(request, ++this.Requests);
			return Task.FromResult<HttpResponseMessage>(_page);
		}
	}

	private sealed class Page : HttpResponseMessage
	{
		public Page(string json, string? pagination = null, string? version = "R7") : base(HttpStatusCode.OK)
		{
			this.Content = new StreamContent(new FragmentedStream(Encoding.UTF8.GetBytes(json)));
			this.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

			if(pagination != null)
				this.Headers.Add("X-Pagination", pagination);
			if(version != null)
				this.Headers.Add("X-Result-Version", version);
		}

		public bool Closed { get; private set; }

		protected override void Dispose(bool disposing)
		{
			this.Closed = true;
			base.Dispose(disposing);
		}
	}

	private sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
	{
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
			base.ReadAsync(buffer[..Math.Min(buffer.Length, 3)], cancellationToken);
	}
	#endregion
}
