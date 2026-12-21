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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Tests.Definitions;

public class ReportDefinitionTests
{
	#region 组装场景
	[Fact]
	public void DailyReportIncludesBothKindsOfHeadersAndFootersAndAllComponents()
	{
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("orders", "mysql", "catalog/sales-v2"));
		builder.Parameters.Add(new("day", "统计日", FieldType.Date, true, false));
		builder.Datasets.Add(new("actual", new DatasetBinding.Query("orders", new QueryRequest.Command("daily"), [new("date", "day")]), ReportSamples.Schema));
		builder.Datasets.Add(new("target", new DatasetBinding.Shared("shared/targets", 3, [new("businessDay", "day")]), ReportSamples.Schema));
		builder.Calculations.Add(ReportSamples.Compare("comparison", "actual", "target"));
		builder.Resources.Add(new("logo", "image/png", new("assets/logo", 2)));
		builder.ReportHeader = new(24000, [new ComponentDefinition.Image("brand", new(0, 0, 20000, 20000), "logo", "公司标志")]);
		builder.ReportFooter = new(18000, [new ComponentDefinition.Line("end", new(0, 0, 180000, 100), "#000000")]);
		builder.Extensions.Add(new("urn:example:authoring", "accent", 1, false, "A&B <预览>"));

		var body = new ReportDefinition.Band(200000,
		[
			new ComponentDefinition.Card("summary", new(0, 0, 180000, 18000), "comparison", "amount", AggregateFunction.Sum, "合计"),
			new ComponentDefinition.Chart("byUnit", new(0, 21000, 180000, 60000), "comparison", ComponentDefinition.ChartKind.Column,
				"unit", "amount", AggregateFunction.Sum),
			new ComponentDefinition.Table("details", new(0, 85000, 180000, 110000), "comparison",
				[new("unit", "区域", 90000), new("amount", "金额", 90000, AggregateFunction.Sum)], true, "unit"),
		]);

		var heading = new ComponentDefinition.TextBox("headline", new(0, 0, 180000, 9000),
			new ReportValue<string>.Formula("fx-v1", "Globals.ReportTitle"), new(fontSize: 5500, color: "#09695B"));
		builder.Sections[0] = new("main", new(210000, 297000, 12000, 15000, 12000, 15000), body,
			new(12000, [heading]), new(9000, [ReportSamples.Text("pageNumber")]));

		var report = builder.Build();
		Assert.Empty(ReportDefinitionValidator.Validate(report));
		Assert.Same(heading, report.Sections["main"].PageHeader!.Items[0]);
		Assert.Equal("pageNumber", report.Sections[0].PageFooter!.Items[0].Name);
		Assert.Equal("A&B <预览>", report.Extensions[0].Value);
		Assert.Equal("end", report.ReportFooter!.Items[0].Name);
		Assert.Equal("brand", report.ReportHeader!.Items[0].Name);
		Assert.True(report.TryGetComponent("byUnit", out var chart));
		Assert.Same(body.Items[1], chart);
		Assert.True(report.TryGetResultSchema("comparison", out var schema));
		Assert.Same(report.Calculations[0].Schema, schema);
		Assert.True(report.TryGetResultSchema("target", out schema));
		Assert.Same(report.Datasets["target"].Schema, schema);
		Assert.False(report.TryGetResultSchema("Target", out _));
		Assert.False(report.TryGetComponent("BYUNIT", out _));
		Assert.Equal("dailyReport", report.Name);
		Assert.Equal("zh-CN", report.Culture);
		Assert.Equal(new Version(0, 2), report.Version);
	}

	[Fact]
	public void MovingThePageHeaderDoesNotChangeAnExistingPreview()
	{
		var builder = ReportSamples.Create();
		var header = new ReportDefinition.Band(10, [ReportSamples.Text("headline")]);
		builder.Sections[0] = builder.Sections[0].WithPageHeader(header);
		builder.Sections.Add(new("other", new(110, 110), new(10, [ReportSamples.Text("otherText")])));
		var first = builder.Build();
		builder.Sections.Clear();

		var edit = first.ToBuilder();
		edit.ReportHeader = edit.Sections[0].PageHeader;
		edit.Sections[0] = edit.Sections[0].WithPageHeader(null);
		edit.Title = "新版";
		var second = edit.Build();
		edit.Sections.RemoveAt(0);
		var third = edit.Build();

		Assert.Null(first.ReportHeader);
		Assert.Same(header, first.Sections[0].PageHeader);
		Assert.Null(second.Sections[0].PageHeader);
		Assert.Same(header, second.ReportHeader);
		Assert.Same(first.Sections[0].Body, second.Sections[0].Body);
		Assert.Same(first.Sections[1], second.Sections[1]);
		Assert.NotEqual(first.Title, second.Title);
		Assert.Equal(2, second.Sections.Count);
		Assert.Single(third.Sections);
		Assert.True(first.TryGetComponent("headline", out var title));
		Assert.True(second.TryGetComponent("headline", out var moved));
		Assert.Same(title, moved);
		Assert.False(third.TryGetComponent("heading", out _));
		Assert.Empty(ReportDefinitionValidator.Validate(second));
	}
	#endregion

	#region 集合语义
	[Fact]
	public void NameLookupIsOrdinalAndEnumerationPreservesDeclarationOrder()
	{
		var builder = ReportSamples.Create();
		builder.Resources.Add(new("logo", "image/png", new("icons/logo", 1)));
		builder.Resources.Insert(0, new("Logo", "image/jpeg", new("icons/photo", 2)));
		builder.Parameters.Add(new("Logo", "图片", FieldType.String, false, true));
		var names = builder.Build().Resources;
		builder.Resources.Clear();

		Assert.Equal(["Logo", "logo"], names.Select(item => item.Name));
		Assert.Same(names[0], names["Logo"]);
		Assert.Equal(1, names.IndexOf("logo"));
		Assert.Equal(-1, names.IndexOf(" logo"));
		Assert.False(names.TryGetValue("LOGO", out _));
		Assert.Throws<KeyNotFoundException>(() => names["LOGO"]);
		Assert.Throws<ArgumentNullException>(() => names.IndexOf(null!));
		Assert.False(typeof(IList<ReportDefinition.Resource>).IsAssignableFrom(names.GetType()));
	}

	[Fact]
	public void InputSequencesAreOwnedAndRepeatedTableFieldsArePreserved()
	{
		var columns = new List<ComponentDefinition.Table.Column> { new("amount", "金额", 5), new("amount", "原值", 5, style: new(format: new ReportValue<string>.Literal("N2"))) };
		var table = new ComponentDefinition.Table("rows", new(0, 0, 10, 10), "result", columns, false);
		var calls = 0;
		var band = new ReportDefinition.Band(10, GetItems());
		var changed = band.WithItems([ReportSamples.Text("other")]);
		columns.Clear();

		Assert.Equal(1, calls);
		Assert.Same(table, band.Items["rows"]);
		Assert.Equal(2, table.Columns.Length);
		Assert.Equal("N2", Assert.IsType<ReportValue<string>.Literal>(table.Columns[1].Style!.Format).Value);
		Assert.Equal("other", changed.Items[0].Name);
		Assert.False(changed.Items.TryGetValue("rows", out _));

		IEnumerable<ComponentDefinition> GetItems()
		{
			calls++;
			yield return table;
		}
	}
	#endregion

	#region 结构诊断
	[Fact]
	public void TryBuildReportsAllConflictsInOrderAndRemainsEditable()
	{
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("sales", "mysql", "catalog/orders"));
		builder.Sources.Add(builder.Sources[0]);
		builder.Datasets.Add(new("result", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Calculations.Add(ReportSamples.Compare("result", "result", "other"));
		builder.ReportFooter = builder.Sections[0].Body;
		builder.Extensions.Add(new("urn:editor", "font", 1, false, "A"));
		builder.Extensions.Add(new("urn:editor", "font", 2, false, "B"));

		Assert.False(builder.TryBuild(out var report, out var errors));
		Assert.Null(report);
		Assert.Equal(["Sources[1].Name", "Calculations[0].Name", "ReportFooter.Items[0].Name", "Extensions[1].Name"],
			errors.Select(error => error.Path));
		Assert.Equal(["Sources[0].Name", "Datasets[0].Name", "Sections[0].Body.Items[0].Name", "Extensions[0].Name"],
			errors.Select(error => error.RelatedPath));
		Assert.All(errors, error => Assert.Equal(ReportDiagnosticStage.Build, error.Stage));
		var failure = Assert.Throws<ReportDefinitionException>(() => builder.Build());
		Assert.Equal(errors.Select(error => error.ToString()), failure.Diagnostics.Select(error => error.ToString()));

		builder.Sources.RemoveAt(1);
		builder.Calculations.Clear();
		builder.ReportFooter = null;
		builder.Extensions.RemoveAt(1);
		Assert.True(builder.TryBuild(out report, out errors));
		Assert.NotNull(report);
		Assert.Empty(errors);
	}

	[Fact]
	public void MissingAndInvalidMetadataAreReportedBeforePublication()
	{
		Assert.Throws<ArgumentException>(() => ReportDefinition.CreateBuilder("daily", "标题", "zh-CN", new Version(0, 10)));
		Assert.Throws<ArgumentException>(() => ReportDefinition.CreateBuilder(" daily", "标题", "zh-CN", ReportDefinition.CurrentVersion));
		var builder = ReportDefinition.CreateBuilder("_daily-1", " ", "bad culture!", ReportDefinition.CurrentVersion);
		builder.Datasets.Add(null!);
		Assert.False(builder.TryBuild(out _, out var errors));
		Assert.Equal(["Title", "Culture", "Datasets[0]", "Sections"], errors.Select(error => error.Path));
	}

	[Fact]
	public void LocalInvariantsRejectMalformedNodesAndDefaultArrays()
	{
		var item = ReportSamples.Text("headline");
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Band(1, []));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Band(1, [item, item]));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Band(1, [null!]));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Band(1, default(ImmutableArray<ComponentDefinition>)));
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Section.PageSettings(100, 100, 0, int.MaxValue, 0, int.MaxValue));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ComponentDefinition.Line("line", default, "#000000"));
		Assert.Throws<ArgumentException>(() => new ComponentDefinition.StyleSettings(color: "#01234z"));
		Assert.Throws<ArgumentException>("format", () => new ComponentDefinition.StyleSettings(format: new ReportValue<string>.Literal("  ")));
		Assert.Throws<ArgumentException>("format", () => new ComponentDefinition.StyleSettings(format: new ReportValue<string>.Literal(new string('x', 257))));
		Assert.Throws<ArgumentException>(() => new DataSourceDefinition("db", "mysql", "Server=db;Password=private"));
		Assert.Throws<ArgumentException>(() => new QueryArgument("day", "bad\n"));
		Assert.Throws<ArgumentOutOfRangeException>(() => new QueryRequest.Command("daily", 1024));
		Assert.Throws<ArgumentOutOfRangeException>(() => new DatasetBinding.Shared("shared/daily", 0));
		Assert.Throws<ArgumentException>(() => new DatasetBinding.Shared("shared/daily", 1, [new("a", "x"), new("a", "y")]));
		Assert.Empty(new DatasetBinding.Query("source", new QueryRequest.Command("daily")).Arguments);
		Assert.Empty(new DatasetBinding.Shared("shared/daily", 1).Arguments);
		Assert.Throws<ArgumentException>(() => new ReportDefinition.Calculation("a", new("compare", 1),
			[new("a", "x"), new("a", "y")], [new("unit")], [new("amount", AggregateFunction.Sum)], ReportSamples.Schema));
	}
	#endregion
}

internal static class ReportSamples
{
	internal static readonly ResultSchema Schema = new(
	[
		new("unit", "区域", FieldType.String, false, FieldRole.Dimension),
		new("amount", "金额", FieldType.Decimal, false, FieldRole.Measure, 18, 2),
	]);

	internal static ReportDefinition.Builder Create()
	{
		var builder = ReportDefinition.CreateBuilder("dailyReport", "区域日报", "zh-CN", ReportDefinition.CurrentVersion);
		builder.Sections.Add(new("main", new(100, 100), new(50, [Text("heading")])));
		return builder;
	}

	internal static ComponentDefinition.TextBox Text(string name) => new(name, new(0, 0, 10, 10), new ReportValue<string>.Literal(""));

	internal static ReportDefinition.Calculation Compare(string name, string left, string right) =>
		new(name, new("builtin/compare", 1), [new("left", left), new("right", right)],
			[new("unit")], [new("amount", AggregateFunction.Sum)], Schema);
}
