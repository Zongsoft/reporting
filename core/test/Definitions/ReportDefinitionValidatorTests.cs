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
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Tests.Definitions;

public class ReportDefinitionValidatorTests
{
	[Fact]
	public void UnresolvedReferencesCanBeBuiltAndRepairedWithoutMutatingTheDraft()
	{
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("rows", new DatasetBinding.Query("db", new QueryRequest.Command("fetch"), [new("p", "day")]), ReportSamples.Schema));
		builder.Sections[0] = builder.Sections[0].WithBody(new(20,
		[
			new ComponentDefinition.Image("icon", new(0, 0, 10, 10), "logo", "标志"),
			new ComponentDefinition.Chart("trend", new(10, 0, 10, 10), "rows", ComponentDefinition.ChartKind.Line, "unit", "Amount", AggregateFunction.Sum),
			new ComponentDefinition.Card("total", new(20, 0, 10, 10), "absent", "amount", AggregateFunction.Sum, "总计"),
		]));

		var draft = builder.Build();
		var errors = ReportDefinitionValidator.Validate(draft);
		Assert.Equal(["SOURCE", "PARAMETER", "RESOURCE", "FIELD", "RESULT"], errors.Select(error => error.Code));
		Assert.Equal("Datasets[0].Binding.Arguments[0].ParameterName", errors[1].Path);
		Assert.Equal("Sections[0].Body.Items[0].ResourceName", errors[2].Path);
		Assert.Equal("Sections[0].Body.Items[1].Measure", errors[3].Path);
		Assert.Equal("Sections[0].Body.Items[2].ResultName", errors[4].Path);
		Assert.All(errors, error => Assert.Equal(ReportDiagnosticStage.Validation, error.Stage));

		var edit = draft.ToBuilder();
		edit.Sources.Add(new("db", "mysql", "catalog/sales"));
		edit.Parameters.Add(new("day", "日期", FieldType.Date, true, false));
		edit.Resources.Add(new("logo", "image/jpeg", new("assets/logo", 1)));
		edit.Sections[0] = edit.Sections[0].WithBody(edit.Sections[0].Body.WithItems([edit.Sections[0].Body.Items["icon"]]));
		Assert.Empty(ReportDefinitionValidator.Validate(edit.Build()));
		Assert.Equal(5, ReportDefinitionValidator.Validate(draft).Length);
	}

	[Fact]
	public void TableOrViewRejectsMappingsAndQueryNamesAreCaseSensitive()
	{
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("Orders", "mysql", "catalog/orders"));
		builder.Parameters.Add(new("day", "日期", FieldType.Date, true, false));
		builder.Datasets.Add(new("rows", new DatasetBinding.Query("orders", new QueryRequest.TableOrView("daily", "reporting"),
			[new("p", "Day")]), ReportSamples.Schema));
		var diagnostics = ReportDefinitionValidator.Validate(builder.Build());
		Assert.Equal(["SOURCE", "TABLE_ARGUMENTS", "PARAMETER"], diagnostics.Select(error => error.Code));
	}

	[Fact]
	public void CalculationInputsAreResolvedInDeclarationOrder()
	{
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("data", new DatasetBinding.Supplied("host"), ReportSamples.Schema));
		builder.Calculations.Add(ReportSamples.Compare("first", "second", "first"));
		builder.Calculations.Add(ReportSamples.Compare("second", "first", "data"));

		var errors = ReportDefinitionValidator.Validate(builder.Build());
		Assert.Equal(["Calculations[1].Name", "Calculations[0].Name"], errors.Select(error => error.RelatedPath));
		Assert.All(errors, error => Assert.Equal("INPUT_ORDER", error.Code));

		builder.Calculations[0] = ReportSamples.Compare("first", "data", "data");
		Assert.Empty(ReportDefinitionValidator.Validate(builder.Build()));
		builder.Datasets[0] = new("data", new DatasetBinding.Supplied("host"),
			new([new("amount", "金额", FieldType.String, false, FieldRole.Detail)]));
		var invalid = ReportDefinitionValidator.Validate(builder.Build());
		Assert.Contains(invalid, error => error.Code == "FIELD" && error.Path == "Calculations[0].Keys[0].Field");
		Assert.Contains(invalid, error => error.Code == "AGGREGATE" && error.RelatedPath == "Calculations[0].Inputs[0].ResultName");
	}

	[Fact]
	public void HeadersAndFootersAreCheckedAgainstTheirOwnFullContentAreas()
	{
		var builder = ReportSamples.Create();
		builder.Sections[0] = builder.Sections[0].WithPageHeader(new(20, [ReportSamples.Text("pageTitle")]));
		builder.Sections.Add(new("end", new(200, 60), new(50, [ReportSamples.Text("body")]), pageFooter: new(10, [ReportSamples.Text("page")])));

		builder.ReportHeader = new(80, [ReportSamples.Text("title")]);
		builder.ReportFooter = new(50, [new ComponentDefinition.Line("rule", new(0, 0, 200, 1), "#AABBCC")]);
		Assert.Empty(ReportDefinitionValidator.Validate(builder.Build()));

		builder.ReportHeader = new(81, [new ComponentDefinition.Line("rule", new(0, 0, 101, 1), "#112233")]);
		builder.ReportFooter = new(51, [ReportSamples.Text("tail")]);
		var diagnostics = ReportDefinitionValidator.Validate(builder.Build());
		Assert.Equal(["ReportHeader.Height", "ReportHeader.Items[0].Box", "ReportFooter.Height"], diagnostics.Select(error => error.Path));
	}

	[Fact]
	public void IntegerOverflowCannotHideOversizedComponentsOrColumns()
	{
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("data", new DatasetBinding.Supplied("host"), ReportSamples.Schema));
		builder.Sections[0] = builder.Sections[0].WithBody(new(50,
		[
			new ComponentDefinition.Table("rows", new(int.MaxValue, int.MaxValue, 10, 10), "data",
				[new("unit", "区域", int.MaxValue, AggregateFunction.Sum), new("amount", "数额", int.MaxValue)], false, "unknown"),
		]));
		var errors = ReportDefinitionValidator.Validate(builder.Build());
		Assert.Equal(["BOX", "COLUMN_WIDTH", "FIELD", "AGGREGATE"], errors.Select(error => error.Code));
		Assert.Equal(
		[
			"Sections[0].Body.Items[0].Box",
			"Sections[0].Body.Items[0].Columns",
			"Sections[0].Body.Items[0].GroupBy",
			"Sections[0].Body.Items[0].Columns[0].Field",
		], errors.Select(error => error.Path));
	}
}
