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

#:project ../../../core/src/Zongsoft.Reporting.csproj
#:property PublishAot=false

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime;

// 评审夹具。从仓库根目录运行，使用本地样例，既不访问网络也不注册全局数据映射。
const string ROOT = "docs/evaluation/http";
XNamespace ns = "http://schemas.zongsoft.com/reporting/http";
var schemas = new XmlSchemaSet { XmlResolver = null };

using(var input = XmlReader.Create(Path.Combine(ROOT, "httpx.xsd"), Settings()))
	schemas.Add(ns.NamespaceName, input);

schemas.Compile();

var forums = File.ReadAllText(Path.Combine(ROOT, "Forums.httpx"));
var targets = File.ReadAllText(Path.Combine(ROOT, "Targets.httpx"));
var forum = Load(forums).Single();
var target = Load(targets).Single();
Ensure(forum.Name == "Discussions.Forums.List" && forum.Descriptor.Parameters.IsEmpty &&
	forum.Descriptor.Schema.Fields.Length == 3);
var files = Directory.EnumerateFiles(ROOT, "*.httpx").ToHashSet(StringComparer.OrdinalIgnoreCase);
Ensure(files.Contains(Path.Combine(ROOT, "Forums.httpx")) && files.Contains(Path.Combine(ROOT, "Targets.httpx")));
Ensure(!Directory.EnumerateFiles(ROOT, "*.mapping", SearchOption.AllDirectories).Any(path => path.EndsWith(".httpx", StringComparison.OrdinalIgnoreCase)));

using var stream = File.OpenRead(Path.Combine(ROOT, "targets.rptj"));
var result = await ReportDefinitionReader.ReadAsync(stream);
var report = result.Definition ?? throw new InvalidOperationException(string.Join(", ", result.Diagnostics));
var dataset = report.Datasets["targets"];
Ensure(dataset.Binding is DatasetBinding.Query { Request: QueryRequest.Command { ResultIndex: 0 } command } &&
	command.Name == target.Name);
Ensure(QueryBinder.Validate(report, dataset.Name, target.Descriptor).IsEmpty);

var reversed = new QueryDescriptor(target.Descriptor.Parameters, new ResultSchema(target.Descriptor.Schema.Fields.Reverse()));
Ensure(!QueryBinder.Validate(report, dataset.Name, reversed).IsEmpty);
var required = Load(targets.Replace("canOmit=\"true\"", "canOmit=\"false\"")).Single();
Ensure(!QueryBinder.Validate(report, dataset.Name, required.Descriptor).IsEmpty);
Console.WriteLine("PASS missing required argument and swapped columns rejected");

var inputs = new Dictionary<string, object?>
{
	["area"] = "A & B/1+%",
	["businessDay"] = new DateOnly(2026, 12, 16),
};
var values = ParameterValues.Bind(report.Parameters, inputs);
var arguments = QueryBinder.Bind(report, dataset.Name, target.Descriptor, values);
Ensure(arguments.Select(item => item.Parameter.Name).SequenceEqual(["date", "region"]));
Ensure(ReferenceEquals(arguments[1].Parameter, target.Descriptor.Parameters[2]));

// 对照同一张报表改用 Shared 后的公开契约。审批与实际的来源授权由宿主负责。
using var sharedStream = File.OpenRead(Path.Combine(ROOT, "targets-shared.rptj"));
var sharedResult = await ReportDefinitionReader.ReadAsync(sharedStream);
var shared = sharedResult.Definition ?? throw new InvalidOperationException(string.Join(", ", sharedResult.Diagnostics));
var sharedDataset = shared.Datasets[dataset.Name];
Ensure(shared.Sources.Count == 0 && shared.Parameters.Count == 1);
Ensure(sharedDataset.Binding is DatasetBinding.Shared { Reference: "sales/daily-targets", Revision: 2 });
Ensure(sharedDataset.Schema.Equals(dataset.Schema));
var published = new QueryDescriptor([new("day", FieldType.Date, false)], target.Descriptor.Schema);
Ensure(QueryBinder.Validate(shared, dataset.Name, published).IsEmpty);
Ensure(!QueryBinder.Validate(shared, dataset.Name, target.Descriptor).IsEmpty);
Ensure(!QueryBinder.Validate(report, dataset.Name, published).IsEmpty);

var allowed = new Dictionary<string, object?> { ["businessDay"] = inputs["businessDay"] };
var bound = QueryBinder.Bind(shared, dataset.Name, published, ParameterValues.Bind(shared.Parameters, allowed));
Ensure(bound.Length == 1 && bound[0].Parameter.Name == "day" && Equals(bound[0].Value, arguments[0].Value));

foreach(var name in new[] { "area", "region", "channel" })
{
	var extra = new Dictionary<string, object?>(allowed) { [name] = "other" };

	try { ParameterValues.Bind(shared.Parameters, extra); }
	catch(ArgumentException) { continue; }

	throw new InvalidOperationException(name);
}

Console.WriteLine("PASS Query and Shared bindings, matching output, swapped descriptors and extra inputs rejected");

var request = target.Command.Element(ns + "request")!;
var query = new List<string>();

foreach(var item in request.Elements(ns + "query"))
{
	var value = (string?)item.Attribute("value");
	if(item.Attribute("parameter") is { } parameter)
	{
		var argument = arguments.SingleOrDefault(entry => entry.Parameter.Name == parameter.Value);
		if(argument == null)
		{
			Ensure(target.Descriptor.TryGetParameter(parameter.Value, out var omitted) && omitted.CanOmit);
			continue;
		}

		value = argument.Value switch
		{
			DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
			string text => text,
			_ => throw new InvalidOperationException(),
		};
	}

	query.Add($"{Attr(item, "name")}={Uri.EscapeDataString(value!)}");
}

var size = Attr(target.Command.Element(ns + "pagination")!, "size");
var url = $"{Attr(request, "path")}?{string.Join('&', query)}&page=1%7C{size}";
Ensure(url == "v1/daily-targets?area=A%20%26%20B%2F1%2B%25&day=2026-12-16&sort=storeId&page=1%7C50");
Console.WriteLine($"{target.Name} -> {url}");

var response = target.Command.Element(ns + "response")!;
using var json = JsonDocument.Parse("""{"result":{"items":[{"amount":123.45,"store":{"id":17}}]}}""");
var row = Select(json.RootElement, Attr(response, "records"))[0];
var fields = response.Elements(ns + "column").Select(item => Select(row, Attr(item, "path"))).ToArray();
Ensure(fields.Length == 2 && fields[0].GetInt64() == 17 && fields[1].GetDecimal() == 123.45m);
Ensure(Segments("/a~1b/~0k/~01").SequenceEqual(["a/b", "~k", "~1"]));
Ensure(Segments("").Length == 0);
Console.WriteLine("PASS schema, report, descriptor, binding, pointer, projection and file isolation");

// 以最小变更生成反例，避免夹具误用与主样例无关的错误。
int rejected = 0;
Reject(targets, "method=\"GET\"", "method=\"POST\"");
Reject(targets, "v1/daily-targets", "https://invalid.example/data");
Reject(targets, "v1/daily-targets", "v1/../data");
Reject(targets, "v1/daily-targets", "v1/%2Fdata");
Reject(targets, "name=\"area\"", "name=\"page\"");
Reject(targets, "name=\"area\"", "name=\"DAY\"");
Reject(targets, "parameter=\"region\"", "parameter=\"Region\"");
Reject(targets, "parameter=\"region\"", "parameter=\"region\" value=\"both\"");
Reject(targets, "parameter=\"region\"", "value=\"unused\"");
Reject(targets, "length=\"64\"", "nullable=\"true\" length=\"64\"");
Reject(targets, "mode=\"fixed\"", "mode=\"live\"");
Reject(targets, " requestHeader=\"X-Result-Version\"", "");
Reject(targets, "records=\"/result/items\"", "records=\"$.result[*]\"");
Reject(targets, "path=\"/amount\"", "path=\"/store\"");
Reject(targets, "path=\"/amount\"", "path=\"/store/id\"");
Reject(targets, "path=\"/amount\"", "path=\"/a~2b\"");
Reject(targets, "type=\"decimal\"", "type=\"decimal\" wireType=\"uint16\"");
Reject(targets, "<member name=\"storeId\"", "<member name=\"unknown\"");
Reject(targets, "size=\"50\"", "size=\"0\"");
Reject(targets, "maxPages=", "maxPage=");
Reject(forums, "X-Data-Schema", "Authorization");
Reject(forums, "context=\"siteId\"", "context=\"userId\"");
Reject(forums, ns.NamespaceName, "http://schemas.zongsoft.com/data");
Reject(forums, "<schema ", "<!DOCTYPE schema><schema ");
var start = forums.IndexOf("<command", StringComparison.Ordinal);
var end = forums.IndexOf("</command>", StringComparison.Ordinal) + "</command>".Length;
var duplicate = forums[start..end];
Reject(forums, "</container>", duplicate + "</container>");
Ensure(Load(forums.Replace("</container>", duplicate.Replace("\"List\"", "\"Second\"") + "</container>")).Count == 2);
Console.WriteLine($"PASS {rejected} mapping rejections and multiple commands");

void Reject(string xml, string find, string replace)
{
	var changed = xml.Replace(find, replace, StringComparison.Ordinal);
	Ensure(xml != changed);

	try { Load(changed); }
	catch(Exception ex) when(ex is XmlSchemaException or XmlException or InvalidDataException)
	{
		rejected++;
		return;
	}

	throw new InvalidOperationException(find);
}

// XSD 核对文件结构。下列检查只覆盖本次评审的样例规则，并非正式解析器。
List<(string Name, XElement Command, QueryDescriptor Descriptor)> Load(string text)
{
	using var reader = XmlReader.Create(new StringReader(text), Settings());
	var file = XDocument.Load(reader, LoadOptions.SetLineInfo);
	Require(file.Root?.Name == ns + "schema");
	file.Validate(schemas, null);
	var entries = new List<(string, XElement, QueryDescriptor)>();
	var names = new HashSet<string>(StringComparer.Ordinal);

	foreach(var container in file.Root!.Elements(ns + "container"))
	{
		foreach(var command in container.Elements(ns + "command"))
		{
			var name = Zongsoft.Data.DataUtility.Qualify(Attr(command, "name"), Attr(container, "name"));
			Require(names.Add(name));
			_ = new QueryRequest.Command(name);
			entries.Add((name, command, Describe(command)));
		}
	}

	return entries;
}

QueryDescriptor Describe(XElement command)
{
	var request = command.Element(ns + "request")!;
	var response = command.Element(ns + "response")!;
	var consistency = command.Element(ns + "consistency")!;
	var parameters = command.Elements(ns + "parameter").Select(item => new QueryDescriptor.Parameter(
		Attr(item, "name"), TypeOf(item), Flag(item, "nullable"), Flag(item, "canOmit"),
		(int?)item.Attribute("length"), Precision(item), Scale(item))).ToArray();
	var columns = response.Elements(ns + "column").Select(item => new ResultField(
		Attr(item, "name"), Attr(item, "label"), TypeOf(item), Flag(item, "nullable"),
		Enum.Parse<FieldRole>(Attr(item, "role"), true), Precision(item), Scale(item))).ToArray();
	var descriptor = new QueryDescriptor(parameters, new ResultSchema(columns));

	foreach(var segment in Attr(request, "path").Split('/'))
		Require(segment is not ("" or "." or "..") && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~'));

	var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "page" };
	var used = new HashSet<string>(StringComparer.Ordinal);

	foreach(var item in request.Elements(ns + "query"))
	{
		Require(names.Add(Attr(item, "name")));
		var parameter = (string?)item.Attribute("parameter");
		Require((parameter != null) != (item.Attribute("value") != null));

		if(parameter != null)
			Require(descriptor.TryGetParameter(parameter, out var p) && !p.Nullable && used.Add(parameter));
	}

	Require(used.Count == parameters.Length);

	var headers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
	foreach(var item in request.Elements(ns + "header"))
	{
		var header = Attr(item, "name");
		Require(headers.Add(header) && header is "X-Data-Schema" or "X-Json-Behaviors");
		Require(Attr(item, "value").All(c => !char.IsControl(c)));
	}

	var incoming = (string?)consistency.Attribute("responseHeader");
	var outgoing = (string?)consistency.Attribute("requestHeader");
	Require(Attr(consistency, "mode") == "fixed" ?
		incoming == "X-Result-Version" && outgoing == incoming && headers.Add(outgoing) :
		incoming == null && outgoing == null);

	Segments(Attr(response, "records"));
	var paths = new List<string[]>();

	foreach(var item in response.Elements().Where(element => element.Name != ns + "key"))
	{
		var path = Segments(Attr(item, "path"));
		Require(path.Length > 0);

		foreach(var other in paths)
		{
			var count = Math.Min(other.Length, path.Length);
			Require(!other.Take(count).SequenceEqual(path.Take(count)));
		}

		paths.Add(path);
		if(item.Name == ns + "check")
			Require(Attr(item, "context") == "siteId" && Attr(item, "wireType") == "uint32");
		else if(item.Attribute("wireType") != null)
			Require(TypeOf(item) == FieldType.Int64);
	}

	var keys = new HashSet<string>(StringComparer.Ordinal);
	foreach(var item in response.Element(ns + "key")!.Elements())
	{
		var key = Attr(item, "name");
		Require(keys.Add(key) && columns.Any(c => c.Name == key && !c.Nullable && c.Type == FieldType.Int64));
	}

	return descriptor;
}

static XmlReaderSettings Settings() => new()
{
	XmlResolver = null,
	DtdProcessing = DtdProcessing.Prohibit,
	MaxCharactersInDocument = 64 * 1024,
};

static string[] Segments(string pointer)
{
	if(pointer.Length == 0)
		return [];

	Require(pointer.StartsWith('/'));
	var parts = pointer[1..].Split('/');

	for(int i = 0; i < parts.Length; i++)
	{
		var part = parts[i];
		Require(part is not ("" or "*"));

		for(int j = 0; j < part.Length; j++)
		{
			if(part[j] == '~')
				Require(++j < part.Length && part[j] is '0' or '1');
		}

		parts[i] = part.Replace("~1", "/").Replace("~0", "~");
	}

	return parts;
}

static JsonElement Select(JsonElement value, string pointer)
{
	foreach(var part in Segments(pointer))
		value = value.GetProperty(part);

	return value;
}

static string Attr(XElement item, string name) => item.Attribute(name)!.Value;
static bool Flag(XElement item, string name) => (bool?)item.Attribute(name) ?? false;
static FieldType TypeOf(XElement item) => Enum.Parse<FieldType>(Attr(item, "type"), true);
static byte? Precision(XElement item) => item.Attribute("precision") is { } value ? checked((byte)(int)value) : null;
static byte? Scale(XElement item) => item.Attribute("scale") is { } value ? checked((byte)(int)value) : null;
static void Require(bool valid)
{
	if(!valid)
		throw new InvalidDataException();
}

static void Ensure(bool valid)
{
	if(!valid)
		throw new InvalidOperationException();
}
