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
using System.Buffers;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Collections.Generic;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime;

// 只验证发布检查、位置表与单次实参的隔离。规则和修订均为本地测试数据。
const string ROOT = "docs/evaluation/http";
using var stream = File.OpenRead(Path.Combine(ROOT, "targets-shared.rptj"));
var loaded = await ReportDefinitionReader.ReadAsync(stream);
var report = loaded.Definition ?? throw new InvalidOperationException();
var dataset = report.Datasets["targets"];
var shared = (DatasetBinding.Shared)dataset.Binding;
var command = ReadTarget(Path.Combine(ROOT, "Targets.httpx"));
var day = new QueryDescriptor.Parameter("day", FieldType.Date, false);
var descriptor = new QueryDescriptor([day], dataset.Schema);
var source = new SharedDatasetBinder.HostRule("salesRegion", 4, new("region", FieldType.String, false, length: 32));
var wrong = new SharedDatasetBinder.HostRule("salesRegion", 5, source.Output);

Argument[] rules = [new Argument.Host("region", "salesRegion"), new Argument.Parameter("date", "day"), new Argument.Omitted("channel")];
var original = SharedDatasetBinder.Create(descriptor, command, rules, [source]);
rules[2] = new Argument.Constant("channel", FieldType.String, "retail");
var retail = SharedDatasetBinder.Create(descriptor, command, rules, [source]);

var revision = new RevisionReference(shared.Reference, shared.Revision);
var catalog = new Dictionary<(string Workspace, RevisionReference Shared, string Approval), SharedDatasetBinder>
{
	[("A", revision, "S42")] = original,
	[("A", new(revision.Reference, 3), "S43")] = retail,
};
Ensure(catalog[("A", revision, "S42")] == original);
Ensure(!catalog.ContainsKey(("B", revision, "S42")) && !catalog.ContainsKey(("A", revision, "S43")));

var today = new DateOnly(2026, 12, 16);
var values = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["businessDay"] = today });
var inputs = QueryBinder.Bind(report, dataset.Name, descriptor, values);
var a = original.Bind(inputs, [new(source, "east")]);
var b = retail.Bind(inputs, [new(source, "west")]);
Ensure(a is [{ Parameter.Name: "date" }, { Parameter.Name: "region", Value: "east" }] && Equals(a[0].Value, today));
Ensure(b is [{ Parameter.Name: "date" }, { Parameter.Name: "channel", Value: "retail" }, { Parameter.Name: "region", Value: "west" }]);
Ensure(ReferenceEquals(a[1].Parameter, command.Parameters[2]) && ReferenceEquals(inputs[0].Parameter, day));
Console.WriteLine("PASS exact catalog lookup, fixed vs omitted, target identity and order");

var other = new QueryDescriptor([new("day", FieldType.Date, false)], dataset.Schema);
var foreign = QueryBinder.Bind(report, dataset.Name, other, values);
var rejected = 0;
Reject(() => SharedDatasetBinder.Create(descriptor, command, [.. rules, rules[1]], [source]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, [rules[0], rules[1]], [source]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, rules, []));
Reject(() => SharedDatasetBinder.Create(descriptor, command, rules, [source, source]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, rules, [new("another", 4, source.Output)]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, rules, [new("salesRegion", 4, new("region", FieldType.String, false, length: 65))]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, rules, [new("salesRegion", 4, new("region", FieldType.String, true))]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, rules, [source, new("other", 1, new("date", FieldType.Date, false))]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, [new Argument.Omitted("region"), rules[1], rules[2]], []));
Reject(() => SharedDatasetBinder.Create(descriptor, command, [rules[0], rules[1], new Argument.Constant("channel", FieldType.String, null)], [source]));
Reject(() => SharedDatasetBinder.Create(descriptor, command, [rules[0], rules[1], new Argument.Parameter("channel", "day")], [source]));
Reject(() => SharedDatasetBinder.Create(descriptor, new(command.Parameters, new ResultSchema(command.Schema.Fields.Reverse())), rules, [source]));
var compileErrors = rejected;
Reject(() => original.Bind(inputs));
Reject(() => original.Bind(inputs, [new(wrong, "east")]));
Reject(() => original.Bind(inputs, [new(source, new string('x', 33))]));
Reject(() => original.Bind(inputs, [default]));
Reject(() => original.Bind(inputs, [new(source, 42L)]));
Reject(() => original.Bind(inputs, [new(source, "east"), new(source, "west")]));
Reject(() => original.Bind(default, [new(source, "east")]));
Reject(() => original.Bind([], [new(source, "east")]));
Reject(() => original.Bind(foreign, [new(source, "east")]));
Reject(() => original.Bind([inputs[0], inputs[0]], [new(source, "east")]));
Ensure(original.Bind(inputs, [new(source, "west")])[1].Value is "west");
Console.WriteLine($"PASS {compileErrors} compilation and {rejected - compileErrors} runtime rejections, then reuse");

// 真实 QueryBinder 在第一个公开输入缺席时压缩数组。宽样例检验池化路径及异常归还。
foreach(var count in new[] { 1, 63, 64, 200 })
{
	var optional = Enumerable.Range(0, count).Select(i => new QueryDescriptor.Parameter($"p{i}", FieldType.String, false, true, 12)).ToArray();
	var signature = new QueryDescriptor([.. optional, day], dataset.Schema);
	var target = new QueryDescriptor([command.Parameters[0], .. optional.Reverse()], command.Schema);
	var mappings = optional.Select(p => new Argument.Parameter(p.Name, p.Name));
	var sparse = SharedDatasetBinder.Create(signature, target, [.. mappings, rules[1]], []);
	var actual = QueryBinder.Bind(report, dataset.Name, signature, values);
	Ensure(actual.Length == 1 && ReferenceEquals(actual[0].Parameter, signature.Parameters[count]));
	Reject(() => sparse.Bind(foreign));
	Ensure(sparse.Bind(actual) is [{ Parameter.Name: "date" }]);
	Measure(sparse, actual);
}

Console.WriteLine("PASS sparse signatures with 2, 64, 65 and 201 inputs");

// 再用两个都提供的公开形参，验证同一类型也不能按数组位置误绑。
var two = new QueryDescriptor([day, new("end", FieldType.Date, false)], dataset.Schema);
var both = report.ToBuilder();
both.Parameters.Add(new("until", "Until", FieldType.Date, true, false));
both.Datasets[0] = new DatasetDefinition(dataset.Name, new DatasetBinding.Shared(revision.Reference, revision.Revision,
	[new("end", "until"), new("day", "businessDay")]), dataset.Schema);
var pairReport = both.Build();
var pair = QueryBinder.Bind(pairReport, dataset.Name, two,
	ParameterValues.Bind(pairReport.Parameters, new Dictionary<string, object?> { ["businessDay"] = today, ["until"] = today.AddDays(1) }));
var swapped = SharedDatasetBinder.Create(two, new([new("finish", FieldType.Date, false), command.Parameters[0]], command.Schema),
	[rules[1], new Argument.Parameter("finish", "end")], []);
var ordered = swapped.Bind(pair);
Ensure(ordered is [{ Parameter.Name: "finish" }, { Parameter.Name: "date" }] && Equals(ordered[0].Value, today.AddDays(1)) && Equals(ordered[1].Value, today));
Reject(() => swapped.Bind([pair[1], pair[0]]));
Reject(() => swapped.Bind([pair[0], pair[0]]));

var empty = new QueryDescriptor([], dataset.Schema);
var nullable = new QueryDescriptor([new("filter", FieldType.String, true, true)], command.Schema);
var explicitNull = SharedDatasetBinder.Create(empty, nullable, [new Argument.Constant("filter", FieldType.String, null)], []);
var absent = SharedDatasetBinder.Create(empty, nullable, [new Argument.Omitted("filter")], []);
Ensure(explicitNull.Bind([]) is [{ Value: null }] && absent.Bind([]).IsEmpty);
Console.WriteLine("PASS reordered targets, duplicate and reversed arguments rejected, null vs omission");

// 同名同修订的另一个装配实例不能代替当前规则。规则按命令目标顺序交付。
var twin = new SharedDatasetBinder.HostRule(source.Key, source.Revision, source.Output);
var otherRule = new SharedDatasetBinder.HostRule("businessUnit", 2, new("unit", FieldType.String, false, length: 8));
var hostsOnly = SharedDatasetBinder.Create(empty, new([otherRule.Output, source.Output], command.Schema),
	[rules[0], new Argument.Host("unit", "businessUnit")], [source, otherRule]);
Ensure(hostsOnly.Rules[0] == otherRule && hostsOnly.Rules[1] == source);
Reject(() => hostsOnly.Bind([], [new(source, "east"), new(otherRule, "sales")]));
Reject(() => hostsOnly.Bind([], [new(otherRule, "sales"), new(twin, "east")]));
Ensure(hostsOnly.Bind([], [new(otherRule, "sales"), new(source, "east")]) is
	[{ Parameter.Name: "unit", Value: "sales" }, { Parameter.Name: "region", Value: "east" }]);
Console.WriteLine("PASS reordered host declarations and different rule identities");

var tomorrow = today.AddDays(1);
var next = QueryBinder.Bind(report, dataset.Name, descriptor,
	ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["businessDay"] = tomorrow }));
Parallel.For(0, 4096, i =>
{
	var east = (i & 1) == 0;
	var region = east ? "east" : "west";
	var result = original.Bind(east ? inputs : next, [new(source, region)]);
	Ensure(result.Length == 2 && Equals(result[0].Value, east ? today : tomorrow) && Equals(result[1].Value, region));
});
Ensure(Equals(a[1].Value, "east") && Equals(b[2].Value, "west"));
Console.WriteLine($"PASS 4096 parallel-loop calls on one binder, {rejected} total rejections");

// 计量已准备好公开实参以后，一个逻辑实参的热路径，排除第一次租用和上游参数绑定。
static void Measure(SharedDatasetBinder binder, ImmutableArray<QueryBinder.Argument> inputs)
{
	const int REPETITIONS = 10000;
	int count = 0;

	for(int i = 0; i < 512; i++)
		Ensure(binder.Bind(inputs).Length == 1);

	var start = GC.GetAllocatedBytesForCurrentThread();

	for(int i = 0; i < REPETITIONS; i++)
		count += binder.Bind(inputs).Length;

	var size = GC.GetAllocatedBytesForCurrentThread() - start;
	Ensure(count == REPETITIONS);
	Console.WriteLine($"width={binder.Descriptor.Parameters.Length} calls={REPETITIONS} bytes/call={(double)size / REPETITIONS:F1}");
}

static void Ensure(bool valid)
{
	if(!valid)
		throw new InvalidOperationException();
}

void Reject(Action action)
{
	try { action(); }
	catch(InvalidDataException) { rejected++; return; }

	throw new InvalidOperationException();
}

// 只提取测试命令的逻辑描述。完整映射由 MappingChecks 独立校验。
static QueryDescriptor ReadTarget(string path)
{
	XNamespace ns = "http://schemas.zongsoft.com/reporting/http";
	var command = XElement.Load(path).Elements(ns + "container").Single().Elements(ns + "command").Single();
	Ensure((string?)command.Attribute("name") == "Daily");
	var parameters = command.Elements(ns + "parameter").Select(x => new QueryDescriptor.Parameter(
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
	#region 公共属性
	public string Name { get; } = name;
	#endregion

	#region 嵌套类型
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
	#endregion
}

// 对应拟议绑定器。用局部规则数组代替未进入公共库的 SharedDatasetDefinition。
// QueryBinder.Argument 的构造函数只在核心库内可见，本实验用只读 Item 模拟输出。
file sealed class SharedDatasetBinder
{
	#region 私有成员
	private readonly ImmutableArray<Slot> _slots;
	private readonly int _fixedCount;
	#endregion

	#region 构造函数
	private SharedDatasetBinder(QueryDescriptor descriptor, QueryDescriptor target, ImmutableArray<Slot> slots, ImmutableArray<HostRule> rules, int fixedCount)
	{
		this.Descriptor = descriptor;
		this.Target = target;
		this.Rules = rules;
		_slots = slots;
		_fixedCount = fixedCount;
	}
	#endregion

	#region 公共属性
	public QueryDescriptor Descriptor { get; }
	public QueryDescriptor Target { get; }
	public ImmutableArray<HostRule> Rules { get; }
	#endregion

	#region 构造方法
	// 实验以首次拒绝为准，正式 TryCreate 返回完整诊断。
	public static SharedDatasetBinder Create(QueryDescriptor descriptor, QueryDescriptor target, Argument[] arguments, HostRule[] hosts)
	{
		Check(descriptor.Schema.Fields.Length == target.Schema.Fields.Length);

		for(int i = 0; i < target.Schema.Fields.Length; i++)
		{
			var a = descriptor.Schema.Fields[i];
			var b = target.Schema.Fields[i];
			Check(a.Name == b.Name && a.Type == b.Type && a.Nullable == b.Nullable && a.Precision == b.Precision && a.Scale == b.Scale);
		}

		var inputs = new Dictionary<string, int>(StringComparer.Ordinal);
		var mappings = new Dictionary<string, Argument>(StringComparer.Ordinal);
		var providers = new Dictionary<string, HostRule>(StringComparer.Ordinal);

		for(int i = 0; i < descriptor.Parameters.Length; i++)
			inputs.Add(descriptor.Parameters[i].Name, i);

		foreach(var argument in arguments)
			Check(mappings.TryAdd(argument.Name, argument));

		foreach(var host in hosts)
			Check(providers.TryAdd(host.Output.Name, host));

		var slots = ImmutableArray.CreateBuilder<Slot>(target.Parameters.Length);
		var rules = ImmutableArray.CreateBuilder<HostRule>(hosts.Length);
		int fixedCount = 0;

		foreach(var parameter in target.Parameters)
		{
			if(!mappings.Remove(parameter.Name, out var argument))
				throw new InvalidDataException();

			switch(argument)
			{
				case Argument.Parameter mapping:
					Check(inputs.Remove(mapping.ParameterName, out var index));
					Check(Fits(descriptor.Parameters[index], parameter));
					slots.Add(new(Kind.Input, index));
					break;
				case Argument.Host mapping:
					if(!providers.Remove(parameter.Name, out var host))
						throw new InvalidDataException();

					Check(host.Key == mapping.Key && host.Revision > 0 && !host.Output.Nullable && !host.Output.CanOmit && Fits(host.Output, parameter));
					slots.Add(new(Kind.Host, rules.Count));
					rules.Add(host);
					break;
				case Argument.Constant constant:
					Check(constant.Type == parameter.Type && Accepts(parameter, constant.Value));
					slots.Add(new(Kind.Constant, -1, new(parameter, constant.Value)));
					fixedCount++;
					break;
				case Argument.Omitted:
					Check(parameter.CanOmit);
					slots.Add(new(Kind.Omitted, -1));
					break;
				default:
					throw new InvalidDataException();
			}
		}

		Check(inputs.Count == 0 && mappings.Count == 0 && providers.Count == 0);
		return new(descriptor, target, slots.MoveToImmutable(), rules.MoveToImmutable(), fixedCount);
	}
	#endregion

	#region 绑定方法
	public ImmutableArray<Item> Bind(ImmutableArray<QueryBinder.Argument> arguments, ReadOnlySpan<HostValue> values = default)
	{
		var parameters = this.Descriptor.Parameters;
		Check(!arguments.IsDefault && arguments.Length <= parameters.Length && values.Length == this.Rules.Length);
		var sparse = arguments.Length != parameters.Length;
		int[]? buffer = null;
		Span<int> indices = !sparse ? default : parameters.Length <= 64 ? stackalloc int[parameters.Length] :
			(buffer = ArrayPool<int>.Shared.Rent(parameters.Length)).AsSpan(0, parameters.Length);

		try
		{
			int position = 0;

			for(int i = 0; i < parameters.Length; i++)
			{
				var parameter = parameters[i];

				if(position < arguments.Length && ReferenceEquals(arguments[position]?.Parameter, parameter))
				{
					Check(Accepts(parameter, arguments[position].Value));

					if(sparse)
						indices[i] = position;

					position++;
				}
				else
				{
					Check(sparse && parameter.CanOmit);
					indices[i] = -1;
				}
			}

			Check(position == arguments.Length);
			var result = ImmutableArray.CreateBuilder<Item>(checked(arguments.Length + values.Length + _fixedCount));

			for(int i = 0; i < _slots.Length; i++)
			{
				var slot = _slots[i];
				var parameter = this.Target.Parameters[i];
				object? value;

				switch(slot.Kind)
				{
					case Kind.Omitted:
						continue;
					case Kind.Constant:
						result.Add(slot.Constant!);
						continue;
					case Kind.Input:
						var index = sparse ? indices[slot.Index] : slot.Index;

						if(index < 0)
							continue;

						value = arguments[index].Value;
						break;
					case Kind.Host:
						var host = values[slot.Index];
						var rule = this.Rules[slot.Index];
						Check(ReferenceEquals(host.Rule, rule) && host.Value != null && Accepts(rule.Output, host.Value));
						value = host.Value;
						break;
					default:
						throw new InvalidDataException();
				}

				Check(Accepts(parameter, value));
				result.Add(new(parameter, value));
			}

			return result.MoveToImmutable();
		}
		finally
		{
			if(buffer != null)
				ArrayPool<int>.Shared.Return(buffer);
		}
	}
	#endregion

	#region 私有方法
	private static void Check(bool valid)
	{
		if(!valid)
			throw new InvalidDataException();
	}

	private static bool Fits(QueryDescriptor.Parameter input, QueryDescriptor.Parameter target) =>
		input.Type == target.Type && (!input.Nullable || target.Nullable) && (!input.CanOmit || target.CanOmit) &&
		(!target.Length.HasValue || input.Length <= target.Length) &&
		(!target.Precision.HasValue || input.Scale <= target.Scale && input.Precision - input.Scale <= target.Precision - target.Scale);

	// 仅覆盖固定夹具中的输入类型。正式实现复用 QueryDescriptor.Parameter.Accepts。
	private static bool Accepts(QueryDescriptor.Parameter target, object? value) => value switch
	{
		null => target.Nullable,
		string text => target.Type == FieldType.String && (!target.Length.HasValue || text.Length <= target.Length),
		DateOnly => target.Type == FieldType.Date,
		_ => false,
	};
	#endregion

	#region 嵌套类型
	private enum Kind { Input, Constant, Host, Omitted }

	private readonly struct Slot(Kind kind, int index, Item? constant = null)
	{
		public Kind Kind { get; } = kind;
		public int Index { get; } = index;
		public Item? Constant { get; } = constant;
	}

	public sealed class HostRule(string key, int revision, QueryDescriptor.Parameter output)
	{
		public string Key { get; } = key;
		public int Revision { get; } = revision;
		public QueryDescriptor.Parameter Output { get; } = output;
	}

	public readonly struct HostValue(HostRule rule, object value)
	{
		public HostRule Rule { get; } = rule;
		public object Value { get; } = value;
	}

	public sealed class Item(QueryDescriptor.Parameter parameter, object? value)
	{
		public QueryDescriptor.Parameter Parameter { get; } = parameter;
		public object? Value { get; } = value;
	}
	#endregion
}
