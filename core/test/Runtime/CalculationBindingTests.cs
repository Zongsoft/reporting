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
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Runtime;

public class CalculationBindingTests
{
	private static readonly ReportCompiler.Dependencies _dependencies = new(functions: [ReportCompiler.Dependencies.Function.Compare]);

	#region 角色与来源
	[Fact]
	public void TwoRolesMayReadOneResultAndIgnoreExtraColumns()
	{
		var builder = ReportSamples.Create();
		var schema = new ResultSchema(
		[
			new("code", "编码", FieldType.Int64, false, FieldRole.Detail),
			new("amount", "实际金额", FieldType.Decimal, false, FieldRole.Measure, 18, 2),
			new("unit", "区域", FieldType.String, false, FieldRole.Dimension),
		]);

		builder.Datasets.Add(new("actual", new DatasetBinding.Supplied("actualRows"), schema));
		builder.Calculations.Add(ReportDefinition.Calculation.Compare("self", "actual", "actual"));
		var compiled = ReportCompiler.Compile(builder.Build(), _dependencies, TestContext.Current.CancellationToken);

		Assert.NotNull(compiled.Plan);
		Assert.Empty(compiled.Diagnostics);
		var inputs = Assert.Single(compiled.Plan.Calculations).Inputs;

		Assert.Equal(["left", "right"], inputs.Select(input => input.Alias));
		Assert.All(inputs, input =>
		{
			Assert.Equal(0, input.Result);
			Assert.Equal(2, Assert.Single(input.Keys));
			Assert.Equal(1, Assert.Single(input.Measures));
		});
	}

	[Theory]
	[InlineData("Right", "Inputs[0].Alias")]
	[InlineData("missing", "Inputs")]
	[InlineData("key", "Keys[0].Field")]
	[InlineData("measure", "Measures[0].Field")]
	[InlineData("count", "Measures[0].Aggregate")]
	public void RequiresExactAliasesKeysAndMeasures(string change, string member)
	{
		var builder = CreateReport();
		var item = builder.Calculations[0];

		builder.Calculations[0] = new(item.Name, item.Function, change switch
		{
			"Right" => [new("Right", "target"), new("left", "actual")],
			"missing" => [new("left", "actual")],
			_ => item.Inputs,
		}, change == "key" ? [new("amount")] : item.Keys, change switch
		{
			"measure" => [new("unit", AggregateFunction.Count)],
			"count" => [new("amount", AggregateFunction.Count)],
			_ => item.Measures,
		}, item.Schema);

		var result = ReportCompiler.Compile(builder.Build(), _dependencies, TestContext.Current.CancellationToken);

		Assert.Null(result.Plan);
		Assert.Contains(result.Diagnostics, error => error.Stage == ReportDiagnosticStage.Compilation &&
			error.Path == $"Calculations[0].{member}");
	}

	[Theory]
	[InlineData("Type")]
	[InlineData("Nullable")]
	[InlineData("Role")]
	[InlineData("Precision")]
	[InlineData("Scale")]
	public void InputConstraintErrorsPointToTheOriginalDeclaration(string property)
	{
		var builder = CreateReport();
		var field = property == "Type" ?
			new ResultField("amount", "金额", FieldType.Int64, false, FieldRole.Measure) :
			new ResultField("amount", "金额", FieldType.Decimal, property == "Nullable",
				property == "Role" ? FieldRole.Detail : FieldRole.Measure, (byte)(property == "Precision" ? 19 : 18), (byte)(property == "Scale" ? 3 : 2));

		builder.Datasets[0] = new("actual", new DatasetBinding.Supplied("actualRows"), new([ReportSamples.Schema.Fields[0], field]));
		var result = ReportCompiler.Compile(builder.Build(), _dependencies, TestContext.Current.CancellationToken);

		Assert.Null(result.Plan);
		var diagnostic = Assert.Single(result.Diagnostics);

		Assert.Equal(ReportDiagnosticStage.Compilation, diagnostic.Stage);
		Assert.Equal($"Datasets[0].Schema.Fields[1].{property}", diagnostic.Path);
		Assert.Equal("Calculations[0].Inputs[1].ResultName", diagnostic.RelatedPath);
	}
	#endregion

	#region 输出结构
	[Fact]
	public void OutputLabelsArePreservedAndDoNotChangeTheDependency()
	{
		var builder = CreateReport();
		var first = ReportCompiler.Compile(builder.Build(), _dependencies, TestContext.Current.CancellationToken);
		var item = builder.Calculations[0];
		var fields = item.Schema.Fields.SetItem(3, new("variance", "预算缺口", FieldType.Decimal, true, FieldRole.Measure, 21, 2));
		builder.Calculations[0] = new(item.Name, item.Function, item.Inputs, item.Keys, item.Measures, new(fields));
		var second = ReportCompiler.Compile(builder.Build(), _dependencies, TestContext.Current.CancellationToken);

		Assert.NotNull(first.Plan);
		Assert.NotNull(second.Plan);
		Assert.Equal(first.Plan.DependencyDigest, second.Plan.DependencyDigest);
		Assert.Equal(item.Schema.Fields[3].Label, first.Plan.Definition.Calculations[0].Schema.Fields[3].Label);
		Assert.Equal("预算缺口", second.Plan.Definition.Calculations[0].Schema.Fields[3].Label);
	}

	[Theory]
	[InlineData("reverse", "Schema.Fields[0].Name")]
	[InlineData("remove", "Schema.Fields")]
	[InlineData("scale", "Schema.Fields[3].Scale")]
	public void RejectsOutputDriftWithoutRepairingTheDefinition(string change, string member)
	{
		var builder = CreateReport();
		var item = builder.Calculations[0];
		var fields = item.Schema.Fields;
		var schema = new ResultSchema(change switch
		{
			"reverse" => fields.Reverse(),
			"remove" => fields.RemoveAt(3),
			_ => fields.SetItem(3, new("variance", "差额", FieldType.Decimal, true, FieldRole.Measure, 21, 3)),
		});

		builder.Calculations[0] = new(item.Name, item.Function, item.Inputs, item.Keys, item.Measures, schema);
		var definition = builder.Build();
		var result = ReportCompiler.Compile(definition, _dependencies, TestContext.Current.CancellationToken);

		Assert.Null(result.Plan);
		Assert.Same(schema, definition.Calculations[0].Schema);
		Assert.Contains(result.Diagnostics, error => error.Path == $"Calculations[0].{member}");
		Assert.All(result.Diagnostics, error => Assert.Equal(ReportDiagnostic.Codes.Compilation.Contract, error.Code));
	}
	#endregion

	private static ReportDefinition.Builder CreateReport()
	{
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("actual", new DatasetBinding.Supplied("actualRows"), ReportSamples.Schema));
		builder.Datasets.Add(new("target", new DatasetBinding.Supplied("targetRows"), ReportSamples.Schema));

		var item = ReportDefinition.Calculation.Compare("comparison", "actual", "target");
		builder.Calculations.Add(new(item.Name, item.Function, [item.Inputs[1], item.Inputs[0]], item.Keys, item.Measures, item.Schema));
		return builder;
	}
}
