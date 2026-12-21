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

using System.Collections.Immutable;

using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Tests.Definitions;

public class ReportEditingTests
{
	#region 编辑定位
	[Fact]
	public void SectionLookupUsesTheCurrentOrderAndRejectsAmbiguousNames()
	{
		var builder = ReportSamples.Create();
		builder.Sections[0] = builder.Sections[0].WithPageHeader(new(10, [ReportSamples.Text("title")]));
		var original = builder.Build();
		var edit = original.ToBuilder();
		var cover = new ReportDefinition.Section("Main", new(100, 100), new(10, [ReportSamples.Text("cover")]));
		edit.Sections.Insert(0, cover);

		int index = edit.GetSectionIndex("main");

		Assert.Equal(0, original.Sections.IndexOf("main"));
		Assert.Equal(0, edit.GetSectionIndex("Main"));
		Assert.Equal(1, index);
		Assert.Throws<KeyNotFoundException>(() => edit.GetSectionIndex("MAIN"));
		Assert.Throws<KeyNotFoundException>(() => edit.GetSectionIndex(" main"));
		Assert.Throws<ArgumentNullException>(() => edit.GetSectionIndex(null!));

		edit.ReportHeader = edit.Sections[index].PageHeader;
		edit.Sections[index] = edit.Sections[index].WithPageHeader(null);
		var updated = edit.Build();

		Assert.Same(cover, updated.Sections[0]);
		Assert.Same(original.Sections[0].PageHeader, updated.ReportHeader);
		Assert.Null(updated.Sections["main"].PageHeader);
		Assert.Null(original.ReportHeader);
		Assert.True(updated.TryGetComponent("title", out var title));
		Assert.Same(original.Sections[0].PageHeader!.Items[0], title);

		edit.Sections.Add(null!);
		Assert.Equal(1, edit.GetSectionIndex("main"));
		edit.Sections.Add(original.Sections[0]);
		Assert.Throws<InvalidOperationException>(() => edit.GetSectionIndex("main"));
		Assert.False(edit.TryBuild(out _, out var diagnostics));
		Assert.Contains(diagnostics, error => error.Path == "Sections[3].Name" && error.RelatedPath == "Sections[1].Name");
		edit.Sections.RemoveAt(3);
		edit.Sections.RemoveAt(2);
		edit.Sections.RemoveAt(0);
		Assert.Equal(0, edit.GetSectionIndex("main"));
	}

	[Fact]
	public void ComponentDiagnosticsKeepTheFirstLocationAcrossSectionsAndBands()
	{
		var builder = ReportSamples.Create();
		var repeated = new ReportDefinition.Band(10, [ReportSamples.Text("same")]);
		builder.ReportHeader = new(10, [ReportSamples.Text("unique"), repeated.Items[0]]);
		builder.Sections[0] = builder.Sections[0].WithPageHeader(repeated).WithPageFooter(repeated);
		builder.Sections.Add(new("other", new(100, 100), repeated));
		builder.ReportFooter = repeated;

		Assert.False(builder.TryBuild(out _, out var diagnostics));
		Assert.Equal(["Sections[0].PageHeader.Items[0].Name", "Sections[0].PageFooter.Items[0].Name",
			"Sections[1].Body.Items[0].Name", "ReportFooter.Items[0].Name"], diagnostics.Select(error => error.Path));
		Assert.All(diagnostics, error => Assert.Equal("ReportHeader.Items[1].Name", error.RelatedPath));
	}

	[Fact]
	public void ChangingPageSettingsPreservesAllBandsAndThePreviousVersion()
	{
		var builder = ReportDefinition.CreateBuilder("sales", "Sales", "en-US", ReportDefinition.CurrentVersion);
		var band = new ReportDefinition.Band(10, [ReportSamples.Text("title")]);
		var section = new ReportDefinition.Section("main", new(100, 100), new(20, [ReportSamples.Text("body")]),
			band, new(10, [ReportSamples.Text("footer")]));
		builder.Sections.Add(section);
		var report = builder.Build();
		var edit = report.ToBuilder();
		var page = new ReportDefinition.Section.PageSettings(150, 90, 1, 2, 3, 4);
		edit.Sections[0] = section.WithPage(page);
		var changed = edit.Build().Sections[0];

		Assert.Equal(ReportDefinition.CurrentVersion, report.Version);
		Assert.Equal(100, report.Sections[0].Page.Width);
		Assert.Same(page, changed.Page);
		Assert.Equal(section.Name, changed.Name);
		Assert.Same(section.Body, changed.Body);
		Assert.Same(section.PageHeader, changed.PageHeader);
		Assert.Same(section.PageFooter, changed.PageFooter);
		Assert.Throws<ArgumentNullException>(() => section.WithPage(null!));
	}
	#endregion

	#region 局部替换
	[Fact]
	public void ReplacingOneLabelKeepsTheTableAndColumnSettings()
	{
		var style = new ComponentDefinition.StyleSettings(alignment: ComponentDefinition.Alignment.Right);
		var format = new ComponentDefinition.StyleSettings(format: new ReportValue<string>.Literal("N2"));
		var table = new ComponentDefinition.Table("details", new(0, 0, 100, 20), "sales",
			[new("amount", "Amount", 40, AggregateFunction.Minimum, format), new("amount", "Maximum", 60, AggregateFunction.Maximum)],
			repeatHeader: true, groupBy: "unit", style: style, visible: new ReportValue<bool>.Literal(false));
		var columns = table.Columns.ToList();
		columns[0] = columns[0].WithLabel("Minimum");
		var changed = table.WithColumns(columns);
		columns.Clear();

		Assert.Equal("Amount", table.Columns[0].Label);
		Assert.Equal(2, changed.Columns.Length);
		Assert.Equal("Minimum", changed.Columns[0].Label);
		Assert.Equal("amount", changed.Columns[0].Field);
		Assert.Equal(40, changed.Columns[0].Width);
		Assert.Equal(AggregateFunction.Minimum, changed.Columns[0].Total);
		Assert.Same(format, changed.Columns[0].Style);
		Assert.Same(table.Columns[1], changed.Columns[1]);
		Assert.Equal(table.Name, changed.Name);
		Assert.Equal(table.Box, changed.Box);
		Assert.Equal(table.ResultName, changed.ResultName);
		Assert.True(changed.RepeatHeader);
		Assert.Equal("unit", changed.GroupBy);
		Assert.Same(style, changed.Style);
		Assert.Same(table.Visible, changed.Visible);
		Assert.Equal(ComponentDefinition.Alignment.Right, changed.Style!.Alignment);
		Assert.Throws<ArgumentException>(() => table.Columns[0].WithLabel(" "));
		Assert.Throws<ArgumentException>(() => table.WithColumns([]));
		Assert.Throws<ArgumentException>(() => table.WithColumns([null!]));
		Assert.Throws<ArgumentException>(() => table.WithColumns(default(ImmutableArray<ComponentDefinition.Table.Column>)));
	}

	[Fact]
	public void MovingEachBranchPreservesItsConcreteTypeAndPayload()
	{
		var box = new ComponentDefinition.Bounds(0, 0, 10, 10);
		var target = new ComponentDefinition.Bounds(2, 3, 20, 30);
		var style = new ComponentDefinition.StyleSettings(color: "#ABCDEF");
		var formula = new ReportValue<string>.Formula("fx-v1", "Globals.ReportTitle");
		var visible = new ReportValue<bool>.Formula("fx", "Parameters.show");
		var text = new ComponentDefinition.TextBox("text", box, formula, style, visible);
		var image = new ComponentDefinition.Image("image", box, "logo", "Company", visible);
		var line = new ComponentDefinition.Line("line", box, "#000000", visible);
		var card = new ComponentDefinition.Card("card", box, "sales", "amount", AggregateFunction.Sum, "Total", style, visible);
		var chart = new ComponentDefinition.Chart("chart", box, "sales", ComponentDefinition.ChartKind.Bar, "unit", "amount", AggregateFunction.Count, style, visible);
		var table = new ComponentDefinition.Table("table", box, "sales", [new("unit", "Unit", 10)], true, "unit", style, visible);

		foreach(var item in new ComponentDefinition[] { text, image, line, card, chart, table })
		{
			var moved = item.WithBox(target);

			Assert.Equal(item.GetType(), moved.GetType());
			Assert.Equal(item.Name, moved.Name);
			Assert.Equal(box, item.Box);
			Assert.Equal(target, moved.Box);
			Assert.Same(visible, moved.Visible);
			Assert.Throws<ArgumentOutOfRangeException>(() => item.WithBox(default));
		}

		Assert.Same(formula, text.WithBox(target).Value);
		Assert.Same(style, text.WithBox(target).Style);
		Assert.Equal("Company", image.WithBox(target).AlternativeText);
		Assert.Equal("logo", image.WithBox(target).ResourceName);
		Assert.Equal("#000000", line.WithBox(target).Color);
		var movedCard = card.WithBox(target);
		Assert.Equal((card.ResultName, card.Field, card.Aggregate, card.Label, style),
			(movedCard.ResultName, movedCard.Field, movedCard.Aggregate, movedCard.Label, movedCard.Style));
		var movedChart = chart.WithBox(target);
		Assert.Equal((chart.ResultName, chart.Kind, chart.Category, chart.Measure, chart.Aggregate, style),
			(movedChart.ResultName, movedChart.Kind, movedChart.Category, movedChart.Measure, movedChart.Aggregate, movedChart.Style));
		var movedTable = table.WithBox(target);
		Assert.Same(table.Columns[0], movedTable.Columns[0]);
		Assert.Equal((table.ResultName, table.GroupBy, table.RepeatHeader, style),
			(movedTable.ResultName, movedTable.GroupBy, movedTable.RepeatHeader, movedTable.Style));
	}
	#endregion
}
