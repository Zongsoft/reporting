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

#:project ../../core/src/Zongsoft.Reporting.csproj
#:property PublishAot=false

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using System.Collections.Generic;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime;

using Parameter = Zongsoft.Reporting.Data.QueryDescriptor.Parameter;

// 仅演示共享入口到已批准命令的第二段绑定。运行前由 http/MappingChecks.cs 独立验证固定夹具。
const string ROOT = "docs/evaluation/http";
var command = ReadTarget(Path.Combine(ROOT, "Targets.httpx"));
using var stream = File.OpenRead(Path.Combine(ROOT, "targets-shared.rptj"));
var loaded = await ReportDefinitionReader.ReadAsync(stream);
var report = loaded.Definition ?? throw new InvalidOperationException(string.Join(", ", loaded.Diagnostics));
var dataset = report.Datasets["targets"];
var shared = (DatasetBinding.Shared)dataset.Binding;
var initial = new RevisionReference(shared.Reference, shared.Revision);
var later = new RevisionReference(initial.Reference, 3);
Ensure(initial == new RevisionReference("sales/daily-targets", 2));

var (descriptor, rules) = ReadExample(Path.Combine(ROOT, "targets.definition.json"));
Ensure(QueryBinder.Validate(report, dataset.Name, descriptor).IsEmpty);
Ensure(rules[2] is Argument.Omitted { Name: "channel" });

var history = new Dictionary<RevisionReference, Plan>
{
	[initial] = new Plan(descriptor, command, rules),
};
rules[2] = new Argument.Constant("channel", FieldType.String, "retail");
history.Add(later, new Plan(descriptor, command, rules));

var date = new DateOnly(2026, 12, 16);
var inputs = new Dictionary<string, object?> { ["businessDay"] = date };
var values = ParameterValues.Bind(report.Parameters, inputs);
var argsForDay = QueryBinder.Bind(report, dataset.Name, descriptor, values);
Ensure(argsForDay.Length == 1 && argsForDay[0].Parameter.Name == "day");
var a = history[initial].Bind(argsForDay, "east");
var b = history[later].Bind(argsForDay, "west");
var c = history[initial].Bind(argsForDay, "west");
Ensure(a.Count == 2 && Equals(a["date"], date) && Equals(a["region"], "east") && !a.ContainsKey("channel"));
Ensure(b.Count == 3 && Equals(b["channel"], "retail") && Equals(b["region"], "west"));
Ensure(Equals(c["region"], "west") && !c.ContainsKey("channel") && Equals(a["region"], "east"));
Ensure(!history.ContainsKey(new(initial.Reference, 4)));
Console.WriteLine("PASS exact revisions, separate host values, omitted vs fixed channel");

// 首位公开形参省略后，实际数组中 day 位于 0，不能使用描述中的下标 1。
var optional = new QueryDescriptor([new("kind", FieldType.String, false, true, 16), descriptor.Parameters[0]], descriptor.Schema);
var mapped = new Plan(optional, command, [rules[0], rules[1], new Argument.Parameter("channel", "kind")]);
var sparse = QueryBinder.Bind(report, dataset.Name, optional, values);
Ensure(sparse.Length == 1 && sparse[0].Parameter.Name == "day");
var actual = mapped.Bind(sparse, "east");
Ensure(Equals(actual["date"], date) && !actual.ContainsKey("channel"));

// 报表即使自行追加内部目标，也不能穿过现有公开描述。
var edited = report.ToBuilder();
edited.Datasets[0] = new DatasetDefinition(dataset.Name, new DatasetBinding.Shared(initial.Reference, initial.Revision,
	[new("day", "businessDay"), new("channel", "businessDay")]), dataset.Schema);
Ensure(!QueryBinder.Validate(edited.Build(), dataset.Name, descriptor).IsEmpty);
Console.WriteLine("PASS sparse public arguments and hidden target rejection");

int failures = 0;
Reject(() => new Plan(descriptor, command, [.. rules, new Argument.Omitted("channel")]));
Reject(() => new Plan(descriptor, command, [rules[0], rules[1]]));
Reject(() => new Plan(descriptor, command, [rules[0], rules[1], new Argument.Omitted("unused")]));
Reject(() => new Plan(descriptor, command, [new Argument.Omitted("region"), rules[1], rules[2]]));
Reject(() => new Plan(descriptor, command, [rules[0], new Argument.Parameter("date", "Day"), rules[2]]));
Reject(() => new Plan(descriptor, command, [rules[0], rules[1], new Argument.Constant("channel", FieldType.String, null)]));
Reject(() => new Plan(descriptor, command, [rules[0], rules[1], new Argument.Constant("channel", FieldType.String, new string('x', 17))]));
Reject(() => new Plan(descriptor, command, [rules[0], rules[1], new Argument.Constant("channel", FieldType.Int64, 0L)]));
Reject(() => new Plan(descriptor, command, [new Argument.Host("region", "other"), rules[1], rules[2]]));
Reject(() => new Plan(descriptor, command, [rules[0], new Argument.Constant("date", FieldType.Date, date), rules[2]]));
Reject(() => new Plan(new QueryDescriptor([new("day", FieldType.Date, true)], dataset.Schema), command, rules));
Reject(() => new Plan(new QueryDescriptor([new("day", FieldType.Date, false, true)], dataset.Schema), command, rules));
Reject(() => new Plan(new QueryDescriptor(descriptor.Parameters, new ResultSchema(dataset.Schema.Fields.Reverse())), command, rules));
Reject(() => history[initial].Bind(argsForDay, null));
Reject(() => history[initial].Bind(argsForDay, new string('x', 65)));
Reject(() => history[initial].Bind([], "east"));

var dec = new Parameter("amount", FieldType.Decimal, false, precision: 8, scale: 2);
Ensure(Plan.Fits(new("a", FieldType.Decimal, false, precision: 7, scale: 1), dec));
Ensure(!Plan.Fits(new("a", FieldType.Decimal, false, precision: 8, scale: 1), dec));
Ensure(!Plan.Fits(new("a", FieldType.Decimal, false, precision: 7, scale: 3), dec));
Console.WriteLine($"PASS {failures} rejection cases and decimal domain checks");

// 用一个可空、可省略的逻辑形参检验 null 与缺席。它不属于 HTTP GET 夹具。
var nullable = new QueryDescriptor([new("filter", FieldType.String, true, true)], command.Schema);
var nothing = new QueryDescriptor([], command.Schema);
var explicitNull = new Plan(nothing, nullable, [new Argument.Constant("filter", FieldType.String, null)]);
var omitted = new Plan(nothing, nullable, [new Argument.Omitted("filter")]);
Ensure(explicitNull.Bind([], null).TryGetValue("filter", out var data) && data == null);
Ensure(!omitted.Bind([], null).ContainsKey("filter"));
Console.WriteLine("PASS explicit null vs omission");

static void Ensure(bool valid)
{
	if(!valid)
		throw new InvalidOperationException();
}

void Reject(Action action)
{
	try { action(); }
	catch(InvalidDataException) { failures++; return; }

	throw new InvalidOperationException();
}

// 仅提取本次讨论的字段。该 JSON 是不含修订与批准信息的测试输入。
static (QueryDescriptor, Argument[]) ReadExample(string path)
{
	using var document = JsonDocument.Parse(File.ReadAllBytes(path));
	var root = document.RootElement;
	var query = root.GetProperty("query");
	var request = query.GetProperty("request").GetProperty("command");
	Ensure(Text(query, "source") == "catalog/sales" && Text(query, "driver") == "http");
	Ensure(new QueryRequest.Command(Text(request, "name"), request.GetProperty("resultIndex").GetInt32()) ==
		new QueryRequest.Command("Sales.Targets.Daily"));

	var parameters = root.GetProperty("parameters").EnumerateArray().Select(x => new Parameter(
		Text(x, "name"), Enum.Parse<FieldType>(Text(x, "type"), true),
		x.GetProperty("nullable").GetBoolean(), x.GetProperty("canOmit").GetBoolean()));
	var fields = root.GetProperty("fields").EnumerateArray().Select(x => new ResultField(
		Text(x, "name"), Text(x, "label"), Enum.Parse<FieldType>(Text(x, "type"), true), x.GetProperty("nullable").GetBoolean(),
		Enum.Parse<FieldRole>(Text(x, "role"), true), Number(x, "precision"), Number(x, "scale")));
	var rules = query.GetProperty("arguments").EnumerateArray().Select(ReadRule).ToArray();
	return (new QueryDescriptor(parameters, new ResultSchema(fields)), rules);

	static string Text(JsonElement obj, string name) => obj.GetProperty(name).GetString() ?? throw new InvalidDataException();
	static byte? Number(JsonElement obj, string name) => obj.TryGetProperty(name, out var property) ? property.GetByte() : null;

	static Argument ReadRule(JsonElement item)
	{
		var name = Text(item, "name");
		Ensure(item.EnumerateObject().Count() == 2);

		if(item.TryGetProperty("parameterName", out var parameter))
			return new Argument.Parameter(name, parameter.GetString()!);

		if(item.TryGetProperty("host", out var host))
			return new Argument.Host(name, host.GetString()!);

		if(item.TryGetProperty("omit", out var omit) && omit.GetBoolean())
			return new Argument.Omitted(name);

		throw new InvalidDataException();
	}
}

// 只读取固定样例需要的成员。正式驱动使用已经过批准的完整 Mapping。
static QueryDescriptor ReadTarget(string path)
{
	XNamespace ns = "http://schemas.zongsoft.com/reporting/http";
	var command = XElement.Load(path).Elements(ns + "container").Single().Elements(ns + "command").Single();
	Ensure((string?)command.Attribute("name") == "Daily");
	var parameters = command.Elements(ns + "parameter").Select(x => new Parameter(
		(string)x.Attribute("name")!, Enum.Parse<FieldType>((string)x.Attribute("type")!, true), false,
		(bool?)x.Attribute("canOmit") ?? false, (int?)x.Attribute("length")));
	var fields = command.Element(ns + "response")!.Elements(ns + "column").Select(x => new ResultField(
		(string)x.Attribute("name")!, (string)x.Attribute("label")!, Enum.Parse<FieldType>((string)x.Attribute("type")!, true),
		false, Enum.Parse<FieldRole>((string)x.Attribute("role")!, true),
		(byte?)(int?)x.Attribute("precision"), (byte?)(int?)x.Attribute("scale")));
	return new QueryDescriptor(parameters, new ResultSchema(fields));
}

file abstract class Argument(string name)
{
	public string Name { get; } = name;

	public sealed class Parameter(string name, string parameterName) : Argument(name)
	{
		public string ParameterName { get; } = parameterName;
	}

	public sealed class Constant(string name, FieldType type, object? value) : Argument(name)
	{
		public FieldType Type { get; } = type;
		public object? Value { get; } = value;
	}

	public sealed class Host(string name, string key) : Argument(name)
	{
		public string Key { get; } = key;
	}

	public sealed class Omitted(string name) : Argument(name) { }
}

// 仅验证装配边界。按目标声明预绑定一次，运行时不保留上一次的任何值。
file sealed class Plan
{
	#region 私有变量
	private readonly QueryDescriptor _published;
	private readonly ImmutableArray<(Parameter Target, Argument Rule)> _bindings;
	#endregion

	#region 构造函数
	public Plan(QueryDescriptor published, QueryDescriptor command, IEnumerable<Argument> rules)
	{
		_published = published;
		Check(published.Schema.Fields.Length == command.Schema.Fields.Length);

		for(int i = 0; i < command.Schema.Fields.Length; i++)
		{
			var field = published.Schema.Fields[i];
			var source = command.Schema.Fields[i];
			Check(field.Name == source.Name && field.Type == source.Type && field.Nullable == source.Nullable &&
				field.Precision == source.Precision && field.Scale == source.Scale);
		}

		var byName = new Dictionary<string, Argument>(StringComparer.Ordinal);
		var used = new HashSet<string>(StringComparer.Ordinal);

		foreach(var rule in rules)
			Check(byName.TryAdd(rule.Name, rule));

		var bindings = ImmutableArray.CreateBuilder<(Parameter, Argument)>(command.Parameters.Length);

		foreach(var target in command.Parameters)
		{
			if(!byName.Remove(target.Name, out var rule))
				throw new InvalidDataException();

			switch(rule)
			{
				case Argument.Parameter p:
					Check(used.Add(p.ParameterName) && published.TryGetParameter(p.ParameterName, out var item) && Fits(item, target));
					break;
				case Argument.Host host:
					Check(host.Key == "salesRegion" && target.Name == "region" && target.Type == FieldType.String);
					break;
				case Argument.Constant c:
					Check(c.Type == target.Type && Accepts(c.Value, target));
					break;
				case Argument.Omitted:
					Check(target.CanOmit);
					break;
				default:
					throw new InvalidDataException();
			}

			bindings.Add((target, rule));
		}

		Check(byName.Count == 0 && used.Count == published.Parameters.Length);
		_bindings = bindings.MoveToImmutable();
	}
	#endregion

	#region 公共方法
	public Dictionary<string, object?> Bind(ImmutableArray<QueryBinder.Argument> arguments, string? salesRegion)
	{
		var inputs = new Dictionary<string, object?>(StringComparer.Ordinal);

		foreach(var item in arguments)
			Check(_published.TryGetParameter(item.Parameter.Name, out var p) && ReferenceEquals(p, item.Parameter) &&
				inputs.TryAdd(item.Parameter.Name, item.Value));

		var result = new Dictionary<string, object?>(StringComparer.Ordinal);

		foreach(var (target, rule) in _bindings)
		{
			object? value;

			switch(rule)
			{
				case Argument.Parameter p:
					if(!inputs.TryGetValue(p.ParameterName, out value))
					{
						Check(_published.TryGetParameter(p.ParameterName, out var entry) && entry.CanOmit && target.CanOmit);
						continue;
					}

					break;
				case Argument.Host:
					value = salesRegion ?? throw new InvalidDataException();
					break;
				case Argument.Constant c:
					value = c.Value;
					break;
				case Argument.Omitted:
					continue;
				default:
					throw new InvalidDataException();
			}

			Check(Accepts(value, target));
			result.Add(target.Name, value);
		}

		return result;
	}

	public static bool Fits(Parameter input, Parameter target) =>
		input.Type == target.Type && (!input.Nullable || target.Nullable) && (!input.CanOmit || target.CanOmit) &&
		(!target.Length.HasValue || input.Length <= target.Length) &&
		(!target.Precision.HasValue || input.Scale <= target.Scale && input.Precision - input.Scale <= target.Precision - target.Scale);
	#endregion

	#region 私有方法
	// 独立实验只需要这两种值。正式实现应在公共库中复用 QueryDescriptor.Parameter.Accepts。
	private static bool Accepts(object? value, Parameter target) => value switch
	{
		null => target.Nullable,
		string text => target.Type == FieldType.String && (!target.Length.HasValue || text.Length <= target.Length),
		DateOnly => target.Type == FieldType.Date,
		_ => false,
	};

	private static void Check(bool valid)
	{
		if(!valid)
			throw new InvalidDataException();
	}
	#endregion
}
