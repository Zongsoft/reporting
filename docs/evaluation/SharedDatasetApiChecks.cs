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
using System.Collections.Generic;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime;

// 只评价调用形态、对象所有权及与现有 QueryBinder 的配合，不实现正式诊断和发布服务。
using var stream = File.OpenRead("docs/evaluation/http/targets-shared.rptj");
var loaded = await ReportDefinitionReader.ReadAsync(stream);
var report = loaded.Definition ?? throw new InvalidOperationException();
var local = report.Datasets["targets"];
using var example = JsonDocument.Parse(File.ReadAllBytes("docs/evaluation/http/targets.definition.json"));
var title = example.RootElement.GetProperty("title").GetString()!;
var fields = example.RootElement.GetProperty("fields");

var definition = SharedDatasetDefinition.CreateBuilder("dailyTargets", title)
	.From("catalog/sales", "http", new QueryRequest.Command("Sales.Targets.Daily"))
	.Map("date", new("day", FieldType.Date, nullable: false))
	.FromHost("region", "salesRegion")
	.Omit("channel")
	.Field(new("storeId", fields[0].GetProperty("label").GetString()!, FieldType.Int64, false, FieldRole.Dimension))
	.Field(new("target", fields[1].GetProperty("label").GetString()!, FieldType.Decimal, false, FieldRole.Measure, 18, 2))
	.Build();

var imported = SharedDatasetDefinition.CreateBuilder("dailyTargets", title, definition.Descriptor.Schema)
	.From("catalog/sales", "http", new QueryRequest.Command("Sales.Targets.Daily"))
	.Map("date", new("day", FieldType.Date, nullable: false))
	.FromHost("region", "salesRegion")
	.Omit("channel")
	.Build();
Ensure(imported.Descriptor.Parameters is [{ Name: "day" }] && imported.Descriptor.Schema.Equals(definition.Descriptor.Schema));
Ensure(imported.Binding.Arguments is [
	SharedDatasetDefinition.Argument.Parameter { Name: "date", ParameterName: "day" },
	SharedDatasetDefinition.Argument.Host { Name: "region", Key: "salesRegion" },
	SharedDatasetDefinition.Argument.Omitted { Name: "channel" }]);

var descriptor = definition.Descriptor;
Ensure(ReferenceEquals(definition.Descriptor, descriptor));
Ensure(descriptor.Parameters.Length == 1 && descriptor.TryGetParameter("day", out _));
Ensure(!descriptor.TryGetParameter("region", out _) && !descriptor.TryGetParameter("channel", out _));
Ensure(QueryBinder.Validate(report, local.Name, descriptor).IsEmpty);
var day = new DateOnly(2026, 12, 16);
var supplied = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["businessDay"] = day });
var bound = QueryBinder.Bind(report, local.Name, descriptor, supplied);
Ensure(bound.Length == 1 && ReferenceEquals(bound[0].Parameter, descriptor.Parameters[0]) && Equals(bound[0].Value, day));
Console.WriteLine("PASS stable descriptor, hidden arguments and real QueryBinder");

var schema = descriptor.Schema;
var editor = SharedDatasetDefinition.CreateBuilder("dailyTargets", title, schema);
editor.Source = definition.Binding.Source;
editor.Driver = definition.Binding.Driver;
editor.Request = definition.Binding.Request;
editor.Parameters.Add(new("day", FieldType.Date, false));
editor.Arguments.Add(new SharedDatasetDefinition.Argument.Parameter("date", "day"));
editor.Arguments.Add(new SharedDatasetDefinition.Argument.Host("region", "salesRegion"));
editor.Arguments.Add(new SharedDatasetDefinition.Argument.Omitted("channel"));
var edited = editor.Build();
Ensure(edited.Descriptor.Schema.Equals(schema) && QueryBinder.Validate(report, local.Name, edited.Descriptor).IsEmpty);
Ensure(edited.Binding.Arguments.Select(item => item.Name).SequenceEqual(["date", "region", "channel"]));
editor.Fields.RemoveAt(1);
editor.Parameters.Clear();
editor.Arguments.Clear();
Ensure(edited.Descriptor.Parameters.Length == 1 && edited.Binding.Arguments.Length == 3);
Ensure(edited.Descriptor.Schema.Fields.Length == 2 && schema.Fields.Length == 2);

var copy = definition.ToBuilder();
var index = copy.GetArgumentIndex("channel");
copy.Arguments[index] = new SharedDatasetDefinition.Argument.Constant("channel", FieldType.String, "retail");
var retail = copy.Build();
Ensure(definition.Binding.Arguments[index] is SharedDatasetDefinition.Argument.Omitted);
Ensure(retail.Binding.Arguments[index] is SharedDatasetDefinition.Argument.Constant { Value: "retail" });
Ensure(QueryBinder.Validate(report, local.Name, retail.Descriptor).IsEmpty);
Ensure(!retail.Binding.Arguments[index].ToString()!.Contains("retail", StringComparison.Ordinal));
Console.WriteLine("PASS separate editor, source schema and revision snapshots");

// 公开声明顺序、命令目标顺序和实参数组下标彼此独立。
var candidate = SharedDatasetDefinition.CreateBuilder("test", title, schema)
	.From("catalog/sales", "http", definition.Binding.Request)
	.Map("date", new("day", FieldType.Date, false))
	.FromHost("region", "salesRegion")
	.Map("channel", new("kind", FieldType.String, false, canOmit: true, length: 16));
var first = candidate.Build();
(candidate.Parameters[0], candidate.Parameters[1]) = (candidate.Parameters[1], candidate.Parameters[0]);
var second = candidate.Build();
Ensure(first.Descriptor.Parameters[0].Name == "day" && second.Descriptor.Parameters[0].Name == "kind");
Ensure(first.Binding.Arguments.SequenceEqual(second.Binding.Arguments));
var sparse = QueryBinder.Bind(report, local.Name, second.Descriptor, supplied);
Ensure(sparse.Length == 1 && ReferenceEquals(sparse[0].Parameter, second.Descriptor.Parameters[1]));

var service = SharedDatasetDefinition.CreateBuilder("mine", title, schema)
	.From("catalog/sales", "service", new QueryRequest.Command("Sales.Targets.Mine"))
	.Map(new("day", FieldType.Date, false))
	.Build();
Ensure(service.Binding.Arguments is [SharedDatasetDefinition.Argument.Parameter { Name: "day", ParameterName: "day" }]);
Ensure(QueryBinder.Validate(report, local.Name, service.Descriptor).IsEmpty);
var fixedQuery = SharedDatasetDefinition.CreateBuilder("fixedQuery", title, schema)
	.From("catalog/sales", "service", new QueryRequest.Command("Sales.Targets.Fixed"))
	.Constant("channel", FieldType.String, "retail")
	.Build();
Ensure(fixedQuery.Descriptor.Parameters.IsEmpty);
Console.WriteLine("PASS independent ordering, sparse arguments, same-name mapping and no Host");

var invalid = definition.ToBuilder();
var targets = invalid.Arguments.Count;
var parameters = invalid.Parameters.Count;
Expect<ArgumentException>(() => invalid.Map("", new("other", FieldType.Date, false)));
Ensure(invalid.Arguments.Count == targets && invalid.Parameters.Count == parameters);
Expect<KeyNotFoundException>(() => invalid.GetArgumentIndex("Channel"));
Expect<ArgumentException>(() => invalid.From("another", "", new QueryRequest.Command("Other")));
Ensure(invalid.Source == definition.Binding.Source && invalid.Driver == definition.Binding.Driver && invalid.Request == definition.Binding.Request);
invalid.Constant("channel", FieldType.String, "retail");
Expect<InvalidOperationException>(() => invalid.GetArgumentIndex("channel"));
Expect<InvalidOperationException>(() => invalid.Build());
invalid.Arguments.RemoveAt(targets);
invalid.Parameters[0] = new("other", FieldType.Date, false);
Expect<InvalidOperationException>(() => invalid.Build());
invalid.Parameters[0] = descriptor.Parameters[0];
invalid.Arguments.Add(new SharedDatasetDefinition.Argument.Parameter("another", "day"));
Expect<InvalidOperationException>(() => invalid.Build());
invalid.Arguments.RemoveAt(targets);
invalid.Parameters.Add(new("unused", FieldType.Date, false));
Expect<InvalidOperationException>(() => invalid.Build());
invalid.Parameters[parameters] = descriptor.Parameters[0];
Expect<InvalidOperationException>(() => invalid.Build());
invalid.Parameters.RemoveAt(parameters);
Ensure(invalid.Build().Descriptor.Schema.Equals(schema));
Console.WriteLine("PASS invalid map, missing or ambiguous target, duplicate, unresolved, repeated and unused input, then repair");

static void Ensure(bool valid)
{
	if(!valid)
		throw new InvalidOperationException();
}

static void Expect<T>(Action action) where T : Exception
{
	try { action(); }
	catch(T) { return; }

	throw new InvalidOperationException();
}

// 仅供本文件中的调用实验。省去完整标识、标量与资源化诊断逻辑。
file sealed class SharedDatasetDefinition
{
	#region 构造函数
	private SharedDatasetDefinition(Builder builder)
	{
		this.Name = builder.Name;
		this.Title = builder.Title;
		this.Descriptor = new QueryDescriptor(builder.Parameters, new ResultSchema(builder.Fields));
		this.Binding = new Query(builder.Source!, builder.Driver!, builder.Request!, [.. builder.Arguments]);
	}
	#endregion

	#region 公共属性
	public string Name { get; }
	public string Title { get; }
	public QueryDescriptor Descriptor { get; }
	public Query Binding { get; }
	#endregion

	#region 构造方法
	public static Builder CreateBuilder(string name, string title) => new(name, title);
	public static Builder CreateBuilder(string name, string title, ResultSchema schema) =>
		new(name, title, schema ?? throw new ArgumentNullException(nameof(schema)));
	public Builder ToBuilder() => new(this);
	#endregion

	#region 嵌套类型
	public sealed class Query
	{
		internal Query(string source, string driver, QueryRequest request, ImmutableArray<Argument> arguments)
		{
			this.Source = source;
			this.Driver = driver;
			this.Request = request;
			this.Arguments = arguments;
		}

		public string Source { get; }
		public string Driver { get; }
		public QueryRequest Request { get; }
		public ImmutableArray<Argument> Arguments { get; }
	}

	public abstract class Argument
	{
		private Argument(string name)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(name);
			this.Name = name;
		}

		public string Name { get; }
		public sealed override string ToString() => this.Name;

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

	public sealed class Builder
	{
		#region 构造函数
		internal Builder(string name, string title, ResultSchema? schema = null)
		{
			this.Name = name;
			this.Title = title;
			this.Fields = schema == null ? [] : [.. schema.Fields];
		}

		internal Builder(SharedDatasetDefinition definition) : this(definition.Name, definition.Title, definition.Descriptor.Schema)
		{
			this.Source = definition.Binding.Source;
			this.Driver = definition.Binding.Driver;
			this.Request = definition.Binding.Request;
			this.Parameters = [.. definition.Descriptor.Parameters];
			this.Arguments = [.. definition.Binding.Arguments];
		}
		#endregion

		#region 公共属性
		public string Name { get; }
		public string Title { get; set; }
		public string? Source { get; set; }
		public string? Driver { get; set; }
		public QueryRequest? Request { get; set; }
		public IList<QueryDescriptor.Parameter> Parameters { get; } = [];
		public IList<Argument> Arguments { get; } = [];
		public IList<ResultField> Fields { get; }
		#endregion

		#region 设置方法
		public Builder From(string source, string driver, QueryRequest request)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(source);
			ArgumentException.ThrowIfNullOrWhiteSpace(driver);
			ArgumentNullException.ThrowIfNull(request);
			this.Source = source;
			this.Driver = driver;
			this.Request = request;
			return this;
		}

		public Builder Map(QueryDescriptor.Parameter parameter)
		{
			ArgumentNullException.ThrowIfNull(parameter);
			return this.Map(parameter.Name, parameter);
		}

		public Builder Map(string name, QueryDescriptor.Parameter parameter)
		{
			ArgumentNullException.ThrowIfNull(parameter);
			var argument = new Argument.Parameter(name, parameter.Name);
			this.Parameters.Add(parameter);
			this.Arguments.Add(argument);
			return this;
		}

		public Builder Constant(string name, FieldType type, object? value) => this.Add(new Argument.Constant(name, type, value));
		public Builder FromHost(string name, string key) => this.Add(new Argument.Host(name, key));
		public Builder Omit(string name) => this.Add(new Argument.Omitted(name));

		public Builder Field(ResultField field)
		{
			ArgumentNullException.ThrowIfNull(field);
			this.Fields.Add(field);
			return this;
		}

		private Builder Add(Argument argument)
		{
			this.Arguments.Add(argument);
			return this;
		}
		#endregion

		#region 公共方法
		public int GetArgumentIndex(string name)
		{
			ArgumentNullException.ThrowIfNull(name);
			int index = -1;

			for(int i = 0; i < this.Arguments.Count; i++)
			{
				if(this.Arguments[i]?.Name != name)
					continue;

				if(index >= 0)
					throw new InvalidOperationException();

				index = i;
			}

			return index >= 0 ? index : throw new KeyNotFoundException();
		}

		// 实验只检查组合关系。正式 Build 和 TryBuild 应共用生成 ReportDiagnostic 的校验逻辑。
		public SharedDatasetDefinition Build()
		{
			if(string.IsNullOrWhiteSpace(this.Source) || string.IsNullOrWhiteSpace(this.Driver) || this.Request == null)
				throw new InvalidOperationException();

			var inputs = new HashSet<string>(StringComparer.Ordinal);
			var targets = new HashSet<string>(StringComparer.Ordinal);

			foreach(var parameter in this.Parameters)
			{
				if(!inputs.Add(parameter.Name))
					throw new InvalidOperationException();
			}

			foreach(var argument in this.Arguments)
			{
				if(!targets.Add(argument.Name) || (argument is Argument.Parameter mapping && !inputs.Remove(mapping.ParameterName)))
					throw new InvalidOperationException();
			}

			if(inputs.Count != 0)
				throw new InvalidOperationException();

			return new SharedDatasetDefinition(this);
		}
		#endregion
	}
	#endregion
}
