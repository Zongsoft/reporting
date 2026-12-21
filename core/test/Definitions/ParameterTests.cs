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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Tests.Definitions;

public class ParameterTests
{
	#region 运行绑定
	[Fact]
	public void RequiredMeansSubmittedAndDefaultsApplyOnlyWhenTheKeyIsAbsent()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("day", "统计日", FieldType.Date, true, false));
		builder.Parameters.Add(new("range", "区间", FieldType.String, true, true));
		builder.Parameters.Add(new("missing", "可省略", FieldType.String, false, true));
		builder.Parameters.Add(new("empty", "可空", FieldType.String, false, true, null));
		builder.Parameters.Add(new("text", "文本", FieldType.String, false, true, "default"));
		builder.Parameters.Add(new("zero", "数量", FieldType.Int64, false, false, 0L));
		builder.Parameters.Add(new("flag", "启用", FieldType.Boolean, false, false, false));
		builder.Parameters.Add(new("amount", "金额", FieldType.Decimal, false, false, 1.20m));
		builder.Parameters.Add(new("instant", "时刻", FieldType.Instant, false, false, DateTimeOffset.UnixEpoch));
		var declarations = builder.Build().Parameters;
		var inputs = new Dictionary<string, object?> { ["day"] = "2024-02-29" };
		Assert.Throws<ArgumentException>(() => ParameterValues.Bind(declarations, inputs));

		inputs.Add("range", null);
		inputs.Add("text", null);
		var values = ParameterValues.Bind(declarations, inputs);
		inputs.Clear();
		Assert.True(values.TryGetValue("day", out var day));
		Assert.Equal(new DateOnly(2024, 2, 29), day);
		Assert.True(values.TryGetValue("range", out var range));
		Assert.Null(range);
		Assert.False(values.TryGetValue("missing", out _));
		Assert.False(declarations["missing"].HasDefaultValue);
		Assert.True(declarations["empty"].HasDefaultValue);
		Assert.True(values.TryGetValue("empty", out var empty));
		Assert.Null(empty);
		Assert.True(values.TryGetValue("text", out var text));
		Assert.Null(text);
		Assert.True(values.TryGetValue("zero", out var zero));
		Assert.Equal(0L, zero);
		Assert.True(values.TryGetValue("flag", out var flag));
		Assert.Equal(false, flag);
		Assert.True(values.TryGetValue("amount", out var amount));
		Assert.Equal(1.20m, amount);
		Assert.True(values.TryGetValue("instant", out var instant));
		Assert.Equal(DateTimeOffset.UnixEpoch, instant);
	}

	[Theory]
	[InlineData("")]
	[InlineData(" ")]
	[InlineData("null")]
	[InlineData("0")]
	public void StringDefaultsAreNotNormalized(string value)
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("message", "消息", FieldType.String, false, false, value));
		var parameters = builder.Build().Parameters;
		var values = ParameterValues.Bind(parameters, new Dictionary<string, object?>());
		Assert.True(values.TryGetValue("message", out var result));
		Assert.Equal(value, result);
	}

	[Fact]
	public void ProgrammaticDefaultsMustBeCompatibleImmutableScalars()
	{
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Parameter("x", "X", FieldType.String, true, true, null));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Parameter("x", "X", FieldType.String, true, false, ""));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Parameter("x", "X", FieldType.String, false, false, null));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Parameter("x", "X", FieldType.String, false, true, new List<string>()));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Parameter("x", "X", FieldType.Boolean, false, false, "false"));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Parameter("x", "X", FieldType.Date, false, false, "2024-02-29"));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Parameter("x", "X", FieldType.Int64, false, false, 1));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ReportDefinition.Parameter("x", "X", (FieldType)99, false, true));
	}

	[Fact]
	public void PublicBindingRejectsWrongCaseUnknownNullAndInvalidInputsInsteadOfUsingDefaults()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("day", "日期", FieldType.Date, false, false, DateOnly.MinValue));
		var parameters = builder.Build().Parameters;
		var inputs = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["Day"] = DateOnly.MaxValue };
		Assert.Throws<ArgumentException>(() => ParameterValues.Bind(parameters, inputs));
		inputs.Clear();
		inputs["day"] = null;
		Assert.Throws<ArgumentException>(() => ParameterValues.Bind(parameters, inputs));
		inputs["day"] = "2025-02-29";
		Assert.Throws<ArgumentException>(() => ParameterValues.Bind(parameters, inputs));
		inputs.Clear();
		inputs["unknown"] = true;
		Assert.Throws<ArgumentException>(() => ParameterValues.Bind(parameters, inputs));
	}
	#endregion

	#region 查询映射
	[Theory]
	[InlineData(true, false, false, null)]
	[InlineData(true, true, false, null)]
	[InlineData(false, false, false, null)]
	[InlineData(false, true, false, null)]
	[InlineData(false, false, true, "value")]
	[InlineData(false, true, true, "value")]
	[InlineData(false, true, true, null)]
	public void DirectMappingRequiresPresenceAndCompatibleNullability(bool required, bool nullable, bool hasDefault, string? value)
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(hasDefault ?
			new("region", "区域", FieldType.String, required, nullable, value) :
			new("region", "区域", FieldType.String, required, nullable));
		builder.Datasets.Add(new("orders", new DatasetBinding.Shared("shared/orders", 1, [new("area", "region")]), ReportSamples.Schema));
		var report = builder.Build();

		foreach(var acceptsNull in new[] { false, true })
		{
			var target = new QueryDescriptor([new("area", FieldType.String, acceptsNull, canOmit: true)], ReportSamples.Schema);
			var diagnostics = QueryBinder.Validate(report, "orders", target);
			Assert.Equal((required || hasDefault) && (!nullable || acceptsNull), diagnostics.IsEmpty);
			Assert.Equal(!required && !hasDefault, diagnostics.Any(error => error.Code == "OPTIONAL_MAPPING"));
			Assert.Equal(nullable && !acceptsNull, diagnostics.Any(error => error.Code == "ARGUMENT"));
		}
	}

	[Fact]
	public void SharedAndLocalBindingsProjectOnlyExplicitArgumentsInDescriptorOrder()
	{
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("orders", "mysql", "catalog/orders"));
		builder.Parameters.Add(new("title", "标题", FieldType.String, true, false));
		builder.Parameters.Add(new("day", "日期", FieldType.Date, false, true, null));
		builder.Parameters.Add(new("other", "其他", FieldType.String, true, false));
		var query = new DatasetBinding.Query("orders", new QueryRequest.Script("sql", "private-query"),
			[new("a", "title"), new("b", "day"), new("c", "title")]);
		var shared = new DatasetBinding.Shared("shared/orders", 3, query.Arguments);
		builder.Datasets.Add(new("actual", query, ReportSamples.Schema));
		builder.Datasets.Add(new("target", shared, ReportSamples.Schema));
		var definition = builder.Build();
		var values = ParameterValues.Bind(definition.Parameters, new Dictionary<string, object?> { ["title"] = "private-value", ["other"] = "unused" });
		var descriptor = new QueryDescriptor(
			[new("c", FieldType.String, false), new("b", FieldType.Date, true), new("other", FieldType.String, false, true), new("a", FieldType.String, false)],
			ReportSamples.Schema);

		foreach(var name in new[] { "actual", "target" })
		{
			var arguments = QueryBinder.Bind(definition, name, descriptor, values);
			Assert.Equal(["c", "b", "a"], arguments.Select(argument => argument.Parameter.Name));
			Assert.Equal("private-value", arguments[0].Value);
			Assert.Null(arguments[1].Value);
			Assert.Equal(FieldType.Date, arguments[1].Parameter.Type);
			Assert.Equal(arguments[2].Value, arguments[0].Value);
			Assert.DoesNotContain("private-value", arguments[0].ToString());
		}

		Assert.Equal(3, QueryBinder.ProjectShared(shared, values).Count);
		Assert.DoesNotContain("private-query", query.ToString());
		Assert.Equal(shared, new DatasetBinding.Shared("shared/orders", 3, [.. query.Arguments]));
		Assert.NotEqual(shared, new DatasetBinding.Shared("shared/orders", 3));
	}

	[Fact]
	public void MissingTargetsUnknownMappingsAndSchemaDriftFailBeforeExecution()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("day", "日期", FieldType.Date, true, false));
		builder.Datasets.Add(new("a", new DatasetBinding.Shared("shared/a", 1, [new("x", "day"), new("y", "day")]), ReportSamples.Schema));
		var report = builder.Build();
		var descriptor = new QueryDescriptor([new("x", FieldType.Instant, false), new("day", FieldType.Date, true)],
			new(ReportSamples.Schema.Fields.Reverse()));
		var errors = QueryBinder.Validate(report, "a", descriptor);
		Assert.Equal(["ARGUMENT", "TARGET", "MISSING_ARGUMENT", "SCHEMA"], errors.Select(error => error.Code));
		Assert.All(errors, error => Assert.Equal(ReportDiagnosticStage.Binding, error.Stage));
		Assert.Equal("Parameters[0]", errors[0].RelatedPath);
		var values = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["day"] = DateOnly.MinValue });
		Assert.Throws<ArgumentException>(() => QueryBinder.Bind(report, "a", descriptor, values));
	}

	[Fact]
	public void TargetConstraintsRejectInvalidDefaultsAndRuntimeValuesWithoutRounding()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("price", "单价", FieldType.Decimal, false, false, 1.231m));
		builder.Datasets.Add(new("orders", new DatasetBinding.Shared("shared/orders", 1, [new("p", "price")]), ReportSamples.Schema));
		var target = new QueryDescriptor([new("p", FieldType.Decimal, false, precision: 3, scale: 2)], ReportSamples.Schema);
		Assert.Equal("ARGUMENT", Assert.Single(QueryBinder.Validate(builder.Build(), "orders", target)).Code);

		builder.Parameters[0] = new("price", "单价", FieldType.Decimal, true, false);
		var report = builder.Build();
		var inputs = new Dictionary<string, object?> { ["price"] = 1.230m };
		Assert.Equal(1.230m, Assert.Single(QueryBinder.Bind(report, "orders", target, ParameterValues.Bind(report.Parameters, inputs))).Value);

		foreach(var invalid in new[] { -10m, 10m, 0.001m })
		{
			inputs["price"] = invalid;
			var values = ParameterValues.Bind(report.Parameters, inputs);
			Assert.Throws<ArgumentException>(() => QueryBinder.Bind(report, "orders", target, values));
		}
	}
	#endregion
}
