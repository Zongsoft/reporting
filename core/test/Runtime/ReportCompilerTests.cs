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

public class ReportCompilerTests
{
	private static readonly ReportCompiler.Dependencies _dependencies = new(functions: [ReportCompiler.Dependencies.Function.Compare]);

	#region 区域日报
	[Fact]
	public async Task BothFilesBindTheSameRolesFieldsAndTable()
	{
		var token = TestContext.Current.CancellationToken;
		var json = await ReadAsync("rptj", token);
		var xml = await ReadAsync("rptx", token);
		var first = Compile(json.Definition!);
		var second = Compile(xml.Definition!);
		Assert.Equal(first.DependencyDigest, second.DependencyDigest);

		foreach(var file in new[] { json, xml })
		{
			var missing = ReportCompiler.Compile(file.Definition!, cancellation: token);
			Assert.Null(missing.Plan);
			var diagnostic = Assert.Single(missing.Diagnostics);
			Assert.Equal("Calculations[0].Function.Reference", diagnostic.Path);
			Assert.True(file.TryGetLocation(diagnostic.Path, out var location));
			Assert.True(location.LineNumber > 0);
		}

		ReportPlan Compile(ReportDefinition report)
		{
			var compiled = ReportCompiler.Compile(report, _dependencies, token);
			Assert.True(compiled.Succeeded);
			Assert.Empty(compiled.Diagnostics);
			var plan = compiled.Plan;
			Assert.Same(report, plan.Definition);
			Assert.Equal(["actual", "target", "comparison"], plan.ResultNames);
			Assert.Equal(["actualRows", "targetRows"], plan.Slots);
			Assert.Equal([0, 1, 2], plan.Producers);
			Assert.Equal([0, 1], plan.Datasets.Select(step => step.Slot));
			var roles = Assert.Single(plan.Calculations).Inputs;
			Assert.Equal(["left", "right"], roles.Select(input => input.Alias));
			Assert.Equal([0, 1], roles.Select(input => input.Result));
			Assert.Equal([0, 1], roles.Select(input => Assert.Single(input.Keys)));
			Assert.Equal([1, 0], roles.Select(input => Assert.Single(input.Measures)));
			var table = Assert.Single(plan.Components);
			Assert.Equal(2, table.Result);
			Assert.Equal([0, 1, 2, 3], table.Fields);
			Assert.Equal("预算缺口", plan.Results[2].Schema.Fields[3].Label);
			return plan;
		}
	}

	[Theory]
	[InlineData("missing", "Calculations[0].Measures[0].Field")]
	[InlineData("cycle", "Calculations[0].Inputs[0].ResultName")]
	[InlineData("unknown", "Calculations[0].Inputs[0].ResultName")]
	[InlineData("revision", "Calculations[0].Function.Revision")]
	public async Task InvalidModelHasNoPlanOrSideEffects(string fault, string path)
	{
		var token = TestContext.Current.CancellationToken;
		var builder = (await ReadAsync("rptj", token)).Definition!.ToBuilder();
		var item = builder.Calculations[0];

		if(fault == "missing")
			builder.Datasets[0] = new("actual", builder.Datasets[0].Binding, new([ReportSamples.Schema.Fields[0]]));
		else if(fault == "revision")
			builder.Calculations[0] = new(item.Name, new(item.Function.Reference, 2), item.Inputs, item.Keys, item.Measures, item.Schema);
		else
		{
			var other = fault == "cycle" ? "next" : "absent";
			builder.Calculations[0] = new(item.Name, item.Function, [new("right", other), item.Inputs[1]], item.Keys, item.Measures, item.Schema);

			if(fault == "cycle")
				builder.Calculations.Add(ReportDefinition.Calculation.Compare("next", "comparison", "actual"));
		}

		var definition = builder.Build();
		var result = ReportCompiler.Compile(definition, _dependencies, token);
		Assert.False(result.Succeeded);
		Assert.Null(result.Plan);
		Assert.Equal(path, result.Diagnostics[0].Path);
		var input = new ReportExecutor.Input([new("actualRows", definition.Datasets[0].Schema, _ => throw new InvalidOperationException())]);
		var error = await Assert.ThrowsAsync<ReportDefinitionException>(() => ReportExecutor.ExecuteAsync(definition, input, token).AsTask());
		Assert.Equal(path, error.Diagnostics[0].Path);
	}

	private static async Task<ReportDefinitionReader.Result> ReadAsync(string extension, CancellationToken cancellation)
	{
		await using var stream = typeof(ReportCompilerTests).Assembly.GetManifestResourceStream("regionalDaily." + extension)!;
		var file = await ReportDefinitionReader.ReadAsync(stream, cancellation);
		Assert.True(file.Succeeded);
		return file;
	}
	#endregion

	#region 位置绑定
	[Fact]
	public void EachLocalMappingIsCheckedEvenWhenApprovalIsShared()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("a", "A", FieldType.Int64, true, false));
		builder.Parameters.Add(new("b", "B", FieldType.Int64, true, false));
		builder.Datasets.Add(new("first", new DatasetBinding.Shared("orders", 1, [new("size", "b")]), ReportSamples.Schema));
		builder.Datasets.Add(new("second", new DatasetBinding.Shared("orders", 1, [new("size", "a")]), ReportSamples.Schema));
		var descriptor = new QueryDescriptor([new("filter", FieldType.String, false, true), new("size", FieldType.Int64, false)], ReportSamples.Schema);
		var dependencies = new ReportCompiler.Dependencies([new("Q1", descriptor, Common.Checksum.Compute("SHA256", "private"u8), new("orders", 1))]);
		var plan = ReportCompiler.Compile(builder.Build(), dependencies, token).Plan!;
		Assert.Single(plan.Queries);
		Assert.Equal((1, 1), Assert.Single(plan.Datasets[0].Mappings));
		Assert.Equal((1, 0), Assert.Single(plan.Datasets[1].Mappings));
		builder.Datasets[1] = new("second", new DatasetBinding.Shared("orders", 1, [new("unknown", "a")]), ReportSamples.Schema);
		var error = ReportCompiler.Compile(builder.Build(), dependencies, token);
		Assert.Null(error.Plan);
		Assert.Equal("Datasets[1].Binding.Arguments[0].Name", error.Diagnostics[0].Path);
	}

	[Fact]
	public void SharedSlotsRequireOneSchemaAndCancellationIsObserved()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("first", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Datasets.Add(new("second", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		var report = builder.Build();
		var plan = ReportCompiler.Compile(report, cancellation: token).Plan!;
		Assert.Equal(0, Assert.Single(plan.Producers));
		Assert.All(plan.Results, result => Assert.Equal(0, result.Body));
		builder.Datasets[1] = new("other", new DatasetBinding.Supplied("rows"), new([ReportSamples.Schema.Fields[0]]));
		var error = Assert.Single(ReportCompiler.Compile(builder.Build(), cancellation: token).Diagnostics);
		Assert.Equal("Datasets[1].Schema", error.Path);
		Assert.Equal("Datasets[0].Schema", error.RelatedPath);
		Assert.Equal("second", plan.ResultNames[1]);
		Assert.Throws<OperationCanceledException>(() => ReportCompiler.Compile(report, cancellation: new(true)));
	}
	#endregion
}
