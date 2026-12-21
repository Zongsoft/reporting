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

using System.Text;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

using Reader = Zongsoft.Reporting.Definitions.ReportDefinitionReader;
using Writer = Zongsoft.Reporting.Definitions.ReportDefinitionWriter;
using Format = Zongsoft.Reporting.Definitions.ReportDefinitionFormat;

namespace Zongsoft.Reporting.Tests.Definitions;

public class DefinitionFileTests
{
	#region 文件往返
	[Theory]
	[InlineData("stores", 4276, 3231)]
	[InlineData("snapshotView", 2038, 1540)]
	public async Task ExamplesHaveOneCanonicalRepresentation(string name, int jsonLength, int xmlLength)
	{
		var json = await Read(Example(name + ".rptj"));
		var xml = await Read(Example(name + ".rptx"));
		Assert.True(json.Succeeded, string.Join(Environment.NewLine, json.Diagnostics));
		Assert.True(xml.Succeeded, string.Join(Environment.NewLine, xml.Diagnostics));
		Assert.Same(Format.Json, json.Format);
		Assert.Same(Format.Xml, xml.Format);
		Assert.Equal(ReportDefinition.CurrentVersion, json.Version);
		Assert.Equal(name, json.Definition.Name);

		foreach(var format in new[] { Format.Json, Format.Xml })
		{
			var bytes = await Write(json.Definition, format);
			Assert.Equal(bytes, await Write(xml.Definition, format));
			Assert.Equal(format == Format.Json ? jsonLength : xmlLength, bytes.Length);
			Assert.Equal((byte)'\n', bytes[^1]);
			Assert.DoesNotContain((byte)'\r', bytes);
			Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
			var result = await Reader.ReadAsync(new MemoryStream(bytes), format, TestContext.Current.CancellationToken);
			Assert.True(result.Succeeded);
			Assert.Equal(bytes, await Write(result.Definition, format));
		}
	}

	[Fact]
	public async Task VisibilityAndFormattingFormulasSurviveConversionAndRetainSourceLocations()
	{
		var json = Example("stores.rptj")
			.Replace("\"style\": { \"fontSize\"", "\"visible\": { \"formula\": { \"language\": \"fx-v1\", \"text\": \"  Parameters.show  \" } }, \"style\": { \"fontSize\"")
			.Replace("\"literal\": \"N2\"", "\"formula\": { \"language\": \"fx-v1\", \"text\": \"Parameters.pattern\" }");
		var xml = Example("stores.rptx")
			.Replace("<style fontSize", "<visible><formula language=\"fx-v1\">  Parameters.show  </formula></visible><style fontSize")
			.Replace("<literal>N2</literal>", "<formula language=\"fx-v1\">Parameters.pattern</formula>");
		var left = await Read(json);
		var right = await Read(xml);
		Assert.True(left.Succeeded, string.Join(Environment.NewLine, left.Diagnostics));
		Assert.True(right.Succeeded, string.Join(Environment.NewLine, right.Diagnostics));

		foreach(var format in new[] { Format.Json, Format.Xml })
		{
			var bytes = await Write(left.Definition, format);
			Assert.Equal(bytes, await Write(right.Definition, format));
			var result = await Read(Encoding.UTF8.GetString(bytes));
			Assert.True(result.Succeeded);
			var visible = Assert.IsType<ReportValue<bool>.Formula>(result.Definition.ReportHeader!.Items[0].Visible);
			Assert.Equal("fx-v1", visible.Language);
			Assert.Equal("  Parameters.show  ", visible.Text);
			var table = Assert.IsType<ComponentDefinition.Table>(result.Definition.Sections[0].Body.Items[0]);
			Assert.True(Assert.IsType<ReportValue<bool>.Literal>(table.Visible).Value);
			var pattern = Assert.IsType<ReportValue<string>.Formula>(table.Columns[1].Style!.Format);
			Assert.Equal("fx-v1", pattern.Language);
			Assert.Equal("Parameters.pattern", pattern.Text);
			Assert.True(result.TryGetLocation("ReportHeader.Items[0].Visible.Text", out var condition));
			Assert.EndsWith(format == Format.Json ? "/visible/formula/text" : "/visible/formula/text()", condition.Path);
			Assert.True(result.TryGetLocation("Sections[0].Body.Items[0].Columns[1].Style.Format.Language", out var language));
			Assert.EndsWith(format == Format.Json ? "/format/formula/language" : "/format/formula/@language", language.Path);
			Assert.Equal(bytes, await Write(result.Definition, format));
		}
	}

	[Fact]
	public async Task ExplicitlyVisibleIsCanonicalizedToTheDefault()
	{
		var json = Example("stores.rptj");
		var implicitValue = await Read(json);
		var explicitValue = await Read(json.Replace("\"name\": \"heading\"", "\"name\": \"heading\", \"visible\": { \"literal\": true }"));
		Assert.True(implicitValue.Succeeded);
		Assert.True(explicitValue.Succeeded);

		foreach(var format in new[] { Format.Json, Format.Xml })
			Assert.Equal(await Write(implicitValue.Definition, format), await Write(explicitValue.Definition, format));
	}

	[Fact]
	public async Task AllQueryFormsCalculationsAndTypedDefaultsSurviveBothFormats()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("none", "无", FieldType.String, false, true));
		builder.Parameters.Add(new("nil", "空", FieldType.String, false, true, null));
		builder.Parameters.Add(new("empty", "空串", FieldType.String, false, false, ""));
		builder.Parameters.Add(new("yes", "启用", FieldType.Boolean, false, false, false));
		builder.Parameters.Add(new("number", "数量", FieldType.Int64, false, false, long.MinValue));
		builder.Parameters.Add(new("rate", "比例", FieldType.Decimal, false, false, 0.1200m));
		builder.Parameters.Add(new("when", "时刻", FieldType.Instant, false, false, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)).AddTicks(1)));
		builder.Sources.Add(new("orders", "mysql", "catalog/sales-v2"));
		builder.Datasets.Add(new("ordersByDay", new DatasetBinding.Query("orders", new QueryRequest.TableOrView("sales", "daily")), ReportSamples.Schema));
		builder.Datasets.Add(new("left", new DatasetBinding.Query("orders", new QueryRequest.Command("daily", 0), [new("from", "when")]), ReportSamples.Schema));
		builder.Datasets.Add(new("right", new DatasetBinding.Query("orders", new QueryRequest.Script("sql", "  select '<&>'\r\n  ")), ReportSamples.Schema));
		builder.Calculations.Add(ReportSamples.Compare("comparison", "left", "right"));
		builder.Resources.Add(new("logo", "image/png", new("assets/logo", 2)));
		builder.ReportHeader = new(50, [
			new ComponentDefinition.Line("start", new(0, 0, 100, 1), "#000000"),
			new ComponentDefinition.Chart("chart", new(0, 1, 80, 45), "comparison", ComponentDefinition.ChartKind.Line, "unit", "amount", AggregateFunction.Sum),
			new ComponentDefinition.Image("brand", new(80, 1, 20, 20), "logo", "标志"),
		]);
		var definition = builder.Build();

		foreach(var format in new[] { Format.Json, Format.Xml })
		{
			var bytes = await Write(definition, format);
			var result = await Read(Encoding.UTF8.GetString(bytes));
			Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
			var report = result.Definition;
			Assert.False(report.Parameters["none"].HasDefaultValue);
			Assert.True(report.Parameters["nil"].HasDefaultValue);
			Assert.Null(report.Parameters["nil"].DefaultValue);
			Assert.Equal("", report.Parameters["empty"].DefaultValue);
			Assert.Equal(false, report.Parameters["yes"].DefaultValue);
			Assert.Equal(long.MinValue, report.Parameters["number"].DefaultValue);
			Assert.Equal(4, decimal.GetBits((decimal)report.Parameters["rate"].DefaultValue!)[3] >> 16);
			Assert.Equal(definition.Parameters["when"].DefaultValue, report.Parameters["when"].DefaultValue);
			Assert.True(result.TryGetLocation("ReportHeader.Items[2].AlternativeText", out var location));
			Assert.Equal(format == Format.Json ? "/reportHeader/items/2/image/alt" : "/report/reportHeader/items/*[3]/alt", location.Path);
			Assert.Equal(bytes, await Write(report, format));
		}
	}

	[Fact]
	public async Task XmlBodyPreservesSpacesAndCombinesMarkup()
	{
		var file = Example("stores.rptx").Replace("A&amp;B &lt;预览&gt;", "  A&amp;<!-- comment --><![CDATA[B <预览>]]>&#13;\n ");
		var result = await Read(file);
		Assert.True(result.Succeeded);
		Assert.Equal("  A&B <预览>\n ", result.Definition.Extensions[0].Value);
	}
	#endregion

	#region 版本与语法
	[Theory]
	[InlineData("", "FORMAT_SYNTAX")]
	[InlineData("<Report/>", "FORMAT_ROOT")]
	[InlineData("[]", "FORMAT_ROOT")]
	[InlineData("<report xmlns='urn:old'/>", "FORMAT_NAMESPACE")]
	[InlineData("<?xml version='1.0' encoding='utf-16'?><report/>", "FORMAT_ENCODING")]
	[InlineData("<!DOCTYPE report><report/>", "FORMAT_SYNTAX")]
	[InlineData("<?exec a?><report/>", "FORMAT_SYNTAX")]
	[InlineData("{\"formatVersion\":\"0.2\"}", "FORMAT_VERSION_MISSING")]
	[InlineData("{\"version\":\"0.02\"}", "FORMAT_VERSION_INVALID")]
	[InlineData("{\"version\":0.2}", "FORMAT_VERSION_INVALID")]
	[InlineData("{\"version\":\"0.2\",}", "FORMAT_SYNTAX")]
	[InlineData("{\"version\":\"0.2\"}{}", "FORMAT_SYNTAX")]
	[InlineData("{\"version\":\"0.2\",\"ver\\u0073ion\":\"0.1\"}", "FORMAT_DUPLICATE")]
	[InlineData("<report formatVersion='0.1' version='0.2'/>", "FORMAT_VERSION_CONFLICT")]
	[InlineData("{\"version\":\"0.2\",\"formatVersion\":\"0.1\"}", "FORMAT_VERSION_CONFLICT")]
	public async Task HeaderFailuresStopBeforeConstruction(string text, string code)
	{
		var result = await Read(text);
		Assert.Null(result.Definition);
		Assert.Null(result.Version);
		Assert.Equal(code, Assert.Single(result.Diagnostics).Code);
	}

	[Fact]
	public async Task VersionCanAppearLastAndUnsupportedVersionsRemainVisible()
	{
		var text = Example("stores.rptj").Replace("  \"version\": \"0.2\",", "").TrimEnd();
		text = text[..^1] + ",\"version\":\"0.2\"}";
		Assert.True((await Read(text)).Succeeded);
		var result = await Read(text.Replace("0.2\"", "0.10\""));
		Assert.Equal(new Version(0, 10), result.Version);
		Assert.Equal("FORMAT_VERSION_UNSUPPORTED", Assert.Single(result.Diagnostics).Code);
	}
	#endregion

	#region 辅助方法
	internal static string Example(string name)
	{
		using var stream = typeof(DefinitionFileTests).Assembly.GetManifestResourceStream(name)!;
		using var reader = new StreamReader(stream, Encoding.UTF8);
		return reader.ReadToEnd().ReplaceLineEndings("\n");
	}

	internal static ValueTask<Reader.Result> Read(string text) => Reader.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), TestContext.Current.CancellationToken);

	internal static async Task<byte[]> Write(ReportDefinition report, ReportDefinitionFormat format)
	{
		using var output = new MemoryStream();
		var result = await Writer.WriteAsync(output, report, format, TestContext.Current.CancellationToken);
		Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
		Assert.Equal(output.Length, result.BytesWritten);
		return output.ToArray();
	}
	#endregion
}
