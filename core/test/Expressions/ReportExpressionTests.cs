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

using System.Globalization;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Expressions;
using Zongsoft.Reporting.Tests.Definitions;

using Scope = Zongsoft.Reporting.Expressions.ReportExpression.Scope;
using Codes = Zongsoft.Reporting.Definitions.ReportDiagnostic.Codes.Compilation;

namespace Zongsoft.Reporting.Tests.Expressions;

public class ReportExpressionTests
{
	#region 类型与作用域
	[Theory]
	[InlineData("Unknown(1)", Codes.Expression, 0)]
	[InlineData("Concat(Globals.Unknown)", Codes.Expression, 15)]
	[InlineData("Parameters.unknown", Codes.Expression, 11)]
	[InlineData("Sum(Results.unknown.amount)", Codes.Expression, 12)]
	[InlineData("Sum(Results.sales.unknown)", Codes.Expression, 18)]
	[InlineData("Sum(Results.sales.unit)", Codes.Type, 4)]
	[InlineData("Concat(Globals.PageNumber)", Codes.Scope, 7)]
	[InlineData("If(true, \"ok\", Concat(Globals.TotalPages))", Codes.Scope, 22)]
	[InlineData("Fields.unit", Codes.Scope, 0)]
	[InlineData("Results.sales.unit", Codes.Scope, 0)]
	[InlineData("Add(true, 1)", Codes.Type, 0)]
	[InlineData("Coalesce(1, \"x\")", Codes.Type, 0)]
	[InlineData("If(false, true, 1)", Codes.Type, 0)]
	[InlineData("Sum(Sum(Results.sales.amount))", Codes.Type, 0)]
	[InlineData("Eval(\"recur\")", Codes.Expression, 0)]
	[InlineData("true", Codes.Type, 0)]
	public void RejectsInvalidReferencesAndTypes(string text, string code, int offset)
	{
		var result = ReportCompiler.Compile(Definition(text), cancellation: TestContext.Current.CancellationToken);
		Assert.False(result.Succeeded);
		var diagnostic = Assert.Single(result.Diagnostics);
		Assert.Equal(ReportDiagnosticStage.Compilation, diagnostic.Stage);
		Assert.Equal("Sections[0].Body.Items[0].Value.Text", diagnostic.Path);
		Assert.Equal(code, diagnostic.Code);
		Assert.Equal(offset, diagnostic.Offset);
	}

	[Fact]
	public async Task LocatesEveryPropertyInBothFileFormatsBeforeExecution()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = Definition("Globals.ReportTitle").ToBuilder();
		var table = new ComponentDefinition.Table("grid", new(0, 0, 40, 40), "sales", [
			new("amount", "Amount", 40, style: new(format: new ReportValue<string>.Formula("fx-v1", "Fields.missing"))),
		], false, style: new(format: new ReportValue<string>.Formula("script", "x")), visible: new ReportValue<bool>.Formula("fx-v1", "1"));
		builder.Sections[0] = builder.Sections[0].WithBody(new(50, [table]));

		foreach(var format in new[] { ReportDefinitionFormat.Json, ReportDefinitionFormat.Xml })
		{
			var document = await RoundTripAsync(builder.Build(), format, token);
			var result = ReportCompiler.Compile(document.Definition!, cancellation: token);
			Assert.Null(result.Plan);
			Assert.Equal(["Visible.Text", "Style.Format.Language", "Columns[0].Style.Format.Text"],
				result.Diagnostics.Select(item => item.Path["Sections[0].Body.Items[0].".Length..]));

			foreach(var diagnostic in result.Diagnostics)
				Assert.True(document.TryGetLocation(diagnostic.Path, out _));

			int opens = 0;
			var slot = new ReportExecutor.Input.Slot("data", ReportSamples.Schema, _ =>
			{
				opens++;
				throw new InvalidOperationException();
			});
			await Assert.ThrowsAsync<ReportDefinitionException>(() => ReportExecutor.ExecuteAsync(document.Definition!, new([slot]), token).AsTask());
			Assert.Equal(0, opens);
		}
	}

	[Fact]
	public void ChecksScopeBeforeLookingAtRowsOrGroups()
	{
		var definition = Definition();
		Assert.False(ReportExpression.TryCompile(definition, "fx-v1", "Fields.unit", FieldType.String, Scope.Row, "missing", out _, out var error));
		Assert.Equal(Codes.Scope, error!.Code);
		Assert.False(ReportExpression.TryCompile(definition, "fx-v1", "Fields.unit", FieldType.String, Scope.Group, "sales", out _, out error));
		Assert.Equal(Codes.Scope, error!.Code);
		Assert.False(ReportExpression.TryCompile(definition, "fx-v1", "Fields.X", FieldType.String, Scope.Row, "sales", out _, out error));
		Assert.Equal(7, error!.Offset);
	}
	#endregion

	#region 试算与执行
	[Fact]
	public async Task SameCompiledPropertiesEvaluateAcrossBothFormats()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = Definition("Concat(Globals.ReportTitle, \" \", Format(Sum(Results.sales.amount), \"N2\"))").ToBuilder();
		builder.Culture = "de-DE";
		var heading = (ComponentDefinition.TextBox)builder.Sections[0].Body.Items[0];
		var column = new ComponentDefinition.Table.Column("amount", "Amount", 40, style: new(format:
			new ReportValue<string>.Formula("fx-v1", "If(GreaterThan(Fields.amount, 1), \"N2\", \"N0\")")));
		var table = new ComponentDefinition.Table("grid", new(0, 10, 40, 30), "sales", [column], false,
			visible: new ReportValue<bool>.Formula("fx-v1", "Equal(Parameters.show, true)"));
		var page = new ComponentDefinition.TextBox("page", new(0, 0, 20, 10), new ReportValue<string>.Formula("fx-v1",
			"Concat(Globals.PageNumber, \" / \", Globals.TotalPages)"));
		builder.Sections[0] = new("main", new(100, 100), new(50, [heading, table]), pageFooter: new(10, [page]));

		foreach(var format in new[] { ReportDefinitionFormat.Json, ReportDefinitionFormat.Xml })
		{
			var document = await RoundTripAsync(builder.Build(), format, token);
			var definition = document.Definition!;
			var plan = ReportCompiler.Compile(definition, cancellation: token).Plan!;
			Assert.Equal(["sales"], plan.LayoutResultNames);
			var input = new ReportExecutor.Input([ReportExecutor.Input.Slot.From("data", new(ReportSamples.Schema, [["A", 1234.5m], ["B", 0m]]))]);
			await using var result = await ReportExecutor.ExecuteAsync(plan, input, token);
			var batches = await result.ReadAsync("sales", token).ToArrayAsync(token);
			var context = CreateContext(definition, batches);
			var section = definition.Sections[0];
			var title = Assert.IsType<ComponentDefinition.TextBox>(section.Body.Items[0]);
			var current = Assert.IsType<ComponentDefinition.Table>(section.Body.Items[1]);
			var footer = Assert.IsType<ComponentDefinition.TextBox>(section.PageFooter!.Items[0]);
			var preview = Compile(definition, ((ReportValue<string>.Formula)title.Value).Text, FieldType.String);
			Assert.Equal(definition.Title + " 1.234,50", preview.Evaluate(context, token));
			Assert.Equal(preview.Evaluate(context, token), plan.Evaluate(title.Value, context, token));
			Assert.True(plan.Evaluate(current.Visible, context, token));
			Assert.Equal("N2", plan.Evaluate(current.Columns[0].Style!.Format!, context.WithRow("sales", batches[0], 0), token));
			Assert.Equal("N0", plan.Evaluate(current.Columns[0].Style!.Format!, context.WithRow("sales", batches[0], 1), token));
			Assert.Equal("2 / 3", plan.Evaluate(footer.Value, context.WithPage(2, 3), token));
			Assert.Throws<InvalidOperationException>(() => plan.Evaluate(footer.Value, context, token));
			Assert.Throws<InvalidOperationException>(() => plan.Evaluate(title.Value, CreateContext(Definition(), []), token));
			Assert.Throws<ArgumentOutOfRangeException>(() => context.WithPage(3, 2));
		}
	}

	[Fact]
	public void SeparatesCurrentGroupFromCompleteResult()
	{
		var definition = Definition();
		var first = new RecordBatch(ReportSamples.Schema, [["A", 5m]]);
		var second = new RecordBatch(ReportSamples.Schema, [["B", 2m], ["B", 3m]]);
		var context = CreateContext(definition, [first, second]);
		var formula = Compile(definition, "Subtract(Sum(Results.sales.amount), Avg(Fields.amount))", FieldType.Decimal, Scope.Group, "sales");
		Assert.Equal(5m, formula.Evaluate(context.WithGroup("sales", [first]), TestContext.Current.CancellationToken));
		Assert.Equal(7.5m, formula.Evaluate(context.WithGroup("sales", [second]), TestContext.Current.CancellationToken));
		Assert.Null(formula.Evaluate(context.WithGroup("sales", []), TestContext.Current.CancellationToken));
		Assert.Throws<InvalidOperationException>(() => formula.Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Equal(3L, Compile(definition, "Count(Results.sales.unit)", FieldType.Int64).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Equal(2m, Compile(definition, "Min(Results.sales.amount)", FieldType.Decimal).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Equal(5m, Compile(definition, "Max(Results.sales.amount)", FieldType.Decimal).Evaluate(context, TestContext.Current.CancellationToken));
	}

	[Fact]
	public void ShortCircuitsBranchesAndPreservesScalarTypes()
	{
		var definition = Definition();
		var context = CreateContext(definition, []);
		Assert.Equal(1m, Compile(definition, "If(Equal(1, 1.0), 1, Divide(1, 0))", FieldType.Decimal).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Equal(2m, Compile(definition, "Coalesce(2, Divide(1, 0))", FieldType.Decimal).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Equal("x", Compile(definition, "Concat(null, \"x\", null)", FieldType.String).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Equal(true, Compile(definition, "IsNull(Sum(Results.sales.amount))", FieldType.Boolean).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Equal(DateTimeOffset.UnixEpoch, Compile(definition, "Globals.ExecutionTime", FieldType.Instant).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Throws<DivideByZeroException>(() => Compile(definition, "Divide(2, 0)", FieldType.Decimal).Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Throws<InvalidDataException>(() => ReportExpression.Format(0m, "N999999999", CultureInfo.InvariantCulture));
		Assert.Throws<InvalidDataException>(() => ReportExpression.Format(new string('x', 65537), null, CultureInfo.InvariantCulture));
	}

	[Fact]
	public void ChargesCachedAggregatesAndChecksCancellation()
	{
		var definition = Definition();
		var batch = new RecordBatch(ReportSamples.Schema, [.. Enumerable.Repeat(System.Collections.Immutable.ImmutableArray.Create<object?>("A", 1m), 500)]);
		var context = CreateContext(definition, [.. Enumerable.Repeat(batch, 250)]);
		var expression = Compile(definition, "Add(Sum(Results.sales.amount), Sum(Results.sales.amount))", FieldType.Decimal);
		Assert.Throws<InvalidDataException>(() => expression.Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Throws<InvalidDataException>(() => expression.Evaluate(context, TestContext.Current.CancellationToken));
		Assert.Throws<OperationCanceledException>(() => expression.Evaluate(context, new(true)));
	}
	#endregion

	#region 辅助方法
	private static ReportDefinition Definition(string text = "Globals.ReportName")
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("show", "Show", FieldType.Boolean, false, true, true));
		builder.Datasets.Add(new("sales", new DatasetBinding.Supplied("data"), ReportSamples.Schema));
		builder.Sections[0] = builder.Sections[0].WithBody(new(50, [
			new ComponentDefinition.TextBox("title", new(0, 0, 10, 10), new ReportValue<string>.Formula("fx-v1", text)),
		]));
		return builder.Build();
	}

	private static ReportExpression.Context CreateContext(ReportDefinition definition, IReadOnlyList<RecordBatch> batches) =>
		new(definition, ParameterValues.Bind(definition.Parameters, new Dictionary<string, object?>()), DateTimeOffset.UnixEpoch,
			new Dictionary<string, IReadOnlyList<RecordBatch>> { ["sales"] = batches });

	private static ReportExpression Compile(ReportDefinition definition, string text, FieldType type, Scope scope = Scope.Report, string? resultName = null)
	{
		Assert.True(ReportExpression.TryCompile(definition, "fx-v1", text, type, scope, resultName, out var expression, out var diagnostic), diagnostic?.ToString());
		return expression;
	}

	private static async Task<ReportDefinitionReader.Result> RoundTripAsync(ReportDefinition definition, ReportDefinitionFormat format, CancellationToken token)
	{
		using var stream = new MemoryStream();
		Assert.True((await ReportDefinitionWriter.WriteAsync(stream, definition, format, token)).Succeeded);
		stream.Position = 0;
		var result = await ReportDefinitionReader.ReadAsync(stream, token);
		Assert.True(result.Succeeded);
		return result;
	}
	#endregion
}
