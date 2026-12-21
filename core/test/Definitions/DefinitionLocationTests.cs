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

using Zongsoft.Reporting.Definitions;

using Reader = Zongsoft.Reporting.Definitions.ReportDefinitionReader;
using static Zongsoft.Reporting.Tests.Definitions.DefinitionFileTests;

namespace Zongsoft.Reporting.Tests.Definitions;

public class DefinitionLocationTests
{
	#region 位置查询
	[Theory]
	[InlineData("rptj", 19, 60, "/datasets/0/binding/shared/arguments/0/parameterName")]
	[InlineData("rptx", 14, 44, "/report/datasets/dataset[1]/binding/shared/arguments/argument[1]/@parameterName")]
	public async Task ValidatorUsesExactSourcePath(string extension, int line, int column, string path)
	{
		var file = Example("stores." + extension);
		int index = file.LastIndexOf("\"day\"", StringComparison.Ordinal);
		var result = await Read(file[..index] + "\"Day\"" + file[(index + 5)..]);
		Assert.True(result.Succeeded);
		var diagnostic = Assert.Single(ReportDefinitionValidator.Validate(result.Definition));
		Assert.Equal("PARAMETER", diagnostic.Code);
		Assert.False(result.TryGetLocation(diagnostic, out _));
		Assert.True(result.TryGetLocation(diagnostic.Path, out var location));
		Assert.Equal((line, column, path), (location.LineNumber, location.ColumnNumber, location.Path));
		Assert.False(location.IsApproximate);
		Assert.Equal(extension == "rptj", location.ByteOffset.HasValue);

		Assert.True(result.TryGetLocation("Datasets[0].Schema", out var schema));
		Assert.True(result.TryGetLocation("Datasets[0].Schema.Fields", out var fields));
		Assert.Equal(schema, fields);
		Assert.True(result.TryGetLocation("Datasets[0].Schema.Fields[1].Scale", out _));
		Assert.True(result.TryGetLocation("Datasets[0].Binding.Reference", out _));
		Assert.True(result.TryGetLocation("Sections[0].Body.Items[0].Columns[1].Style.Alignment", out _));
		Assert.True(result.TryGetLocation("Parameters[0].DefaultValue", out var literal));
		Assert.EndsWith("/literal", literal.Path);

		foreach(var invalid in new[] { "datasets", "Datasets.", "Datasets[-1]", "Datasets[00]", "Datasets[0].Fields", "Datasets[0].Schema[0]",
			"Datasets[0].Schema.Fields[2]", "Datasets[0].Binding.Shared.Reference", "Sections[0]..Body", "Sections[999999999999]", "Version[0]" })
			Assert.False(result.TryGetLocation(invalid, out _), invalid);
	}

	[Theory]
	[InlineData("rptj", 87, 17, 33, 17, "/reportFooter/items/0/card/name")]
	[InlineData("rptx", 75, 13, 29, 16, "/report/reportFooter/items/*[1]/@name")]
	public async Task RootBuildKeepsBothDeclarations(string extension, int line, int column, int firstLine, int firstColumn, string path)
	{
		var file = Example("stores." + extension).Replace("grandTotal", "heading");
		var result = await Read(file);
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal("DUPLICATE", error.Code);
		Assert.Null(result.Definition);
		Assert.True(result.TryGetLocation(error, out var primary));
		Assert.True(result.TryGetRelatedLocation(error, out var related));
		Assert.Equal((line, column, path), (primary.LineNumber, primary.ColumnNumber, primary.Path));
		Assert.Equal((firstLine, firstColumn), (related.LineNumber, related.ColumnNumber));
		Assert.False((await Read(file)).TryGetRelatedLocation(error, out _));
	}

	[Fact]
	public async Task EscapedDuplicateUsesKeyOffsetsAndRetainsOriginalColumns()
	{
		var file = "\uFEFF" + Example("stores.rptj").Replace("\"name\": \"stores\",", "\"name\":\"stores\",\"na\\u006de\":\"next\",").ReplaceLineEndings("\r\n");
		var result = await Read(file);
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal("FORMAT_DUPLICATE", error.Code);
		Assert.True(result.TryGetLocation(error, out var second));
		Assert.True(result.TryGetRelatedLocation(error, out var first));
		Assert.Equal((3, 19, "/name"), (second.LineNumber, second.ColumnNumber, second.Path));
		Assert.Equal((3, 3, "/name"), (first.LineNumber, first.ColumnNumber, first.Path));
		Assert.Equal(Encoding.UTF8.GetByteCount(file[..file.IndexOf("\"na\\", StringComparison.Ordinal)]), second.ByteOffset);
		Assert.False(result.TryGetLocation("Name", out _));
	}

	[Fact]
	public async Task ColumnsCountUtf16AndOffsetsCountOriginalBytes()
	{
		var file = "\uFEFF" + Example("stores.rptj").Replace("\"门店日报\",", "\"名😀\",\"~/\":{},").Replace("\n", "");
		var result = await Read(file);
		var error = Assert.Single(result.Diagnostics);
		Assert.True(result.TryGetLocation(error, out var location));
		int index = file.IndexOf("\"~/\"", StringComparison.Ordinal);
		Assert.Equal(index, location.ColumnNumber);
		Assert.Equal(Encoding.UTF8.GetByteCount(file[..index]), location.ByteOffset);
		Assert.Equal("/~0~1", location.Path);
	}
	#endregion

	#region 错误恢复
	[Theory]
	[InlineData("\"revision\": 3", "\"revision\": \"3\"", "FORMAT_TYPE", "Datasets[0].Binding.Revision")]
	[InlineData("\"literal\": \"N2\"", "\"literal\": \" \"", "FORMAT_LEXICAL", "Sections[0].Body.Items[0].Columns[1].Style.Format")]
	[InlineData("{ \"literal\": \"N2\" }", "\"N2\"", "FORMAT_TYPE", "Sections[0].Body.Items[0].Columns[1].Style.Format")]
	[InlineData("\"literal\": \"N2\"", "\"literal\": \"N2\", \"formula\": {}", "FORMAT_CHOICE", "Sections[0].Body.Items[0].Columns[1].Style.Format")]
	[InlineData("\"name\": \"heading\"", "\"name\": \"heading\", \"visible\": { \"literal\": \"false\" }", "FORMAT_TYPE", "ReportHeader.Items[0].Visible")]
	[InlineData("\"name\": \"heading\"", "\"name\": \"heading\", \"visible\": {}", "FORMAT_CHOICE", "ReportHeader.Items[0].Visible")]
	[InlineData("\"revision\": 3", "\"revision\": 3.0", "FORMAT_LEXICAL", "Datasets[0].Binding.Revision")]
	[InlineData("\"revision\": 3", "\"revision\": 0", "FORMAT_RANGE", "Datasets[0].Binding.Revision")]
	[InlineData("\"scale\": 2", "\"scale\": 19", "FIELD_PRECISION", "Datasets[0].Schema.Fields[1].Scale")]
	[InlineData("\"required\": false, \"nullable\"", "\"required\": true, \"nullable\"", "PARAMETER_DEFAULT", "Parameters[0].DefaultValue")]
	[InlineData("\"literal\": \"2026-12-16\"", "\"literal\": \"2026-02-29\"", "FORMAT_RANGE", "Parameters[0].DefaultValue")]
	[InlineData("\"literal\": \"2026-12-16\"", "\"isNull\": true, \"literal\": \"\"", "FORMAT_CHOICE", "Parameters[0].DefaultValue")]
	[InlineData("\"marginLeft\": 15000", "\"marginLeft\": 210000", "PAGE_MARGIN", "Sections[0].Page.MarginRight")]
	[InlineData("\"title\": \"门店日报\"", "\"title\": \"\\uD800\"", "FORMAT_CHARACTER", "Title")]
	public async Task LocalErrorHasOneCause(string original, string replacement, string code, string path)
	{
		var result = await Read(Example("stores.rptj").Replace(original, replacement));
		Assert.False(result.Succeeded);
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal(code, error.Code);
		Assert.Equal(path, error.Path);
		Assert.True(result.TryGetLocation(error, out _));

		if(error.RelatedPath != null)
			Assert.True(result.TryGetRelatedLocation(error, out _));
	}

	[Fact]
	public async Task XmlRejectsBareFormatsAndInvalidVisibilityLiterals()
	{
		var file = Example("stores.rptx")
			.Replace("<style fontSize", "<visible><literal>False</literal></visible><style fontSize")
			.Replace("<format><literal>N2</literal></format>", "<format>N2</format>");
		var result = await Read(file);
		Assert.False(result.Succeeded);
		Assert.Equal(["FORMAT_LEXICAL", "FORMAT_TYPE"], result.Diagnostics.Select(error => error.Code));
		Assert.Equal(["ReportHeader.Items[0].Visible", "Sections[0].Body.Items[0].Columns[1].Style.Format"], result.Diagnostics.Select(error => error.Path));
	}

	[Fact]
	public async Task UnknownNamesDoNotLeakIntoMessages()
	{
		var file = Example("stores.rptj").Replace("\"sections\":", "\"secret\":{},\"secr\\u0065t\":[],\"sections\":");
		var result = await Read(file);
		Assert.Equal(["FORMAT_UNKNOWN", "FORMAT_DUPLICATE"], result.Diagnostics.Select(d => d.Code));
		Assert.All(result.Diagnostics, error => Assert.DoesNotContain("secret", error.Message));
		Assert.True(result.TryGetRelatedLocation(result.Diagnostics[1], out var first));
		Assert.Equal("/secret", first.Path);
		Assert.True(result.TryGetLocation("Sections[0].Body", out _));
	}

	[Fact]
	public async Task InvalidChildrenDoNotRenumberSiblings()
	{
		var file = Example("stores.rptx").Replace("<argument name=\"date\" parameterName=\"day\"/>",
			"<argument parameterName=\"day\"/><argument name=\"other\" parameterName=\"!\"/>");
		var result = await Read(file);
		Assert.Equal(["Datasets[0].Binding.Arguments[0].Name", "Datasets[0].Binding.Arguments[1].ParameterName"], result.Diagnostics.Select(d => d.Path));
		Assert.True(result.TryGetLocation(result.Diagnostics[0], out var first));
		Assert.True(first.IsApproximate);
		Assert.False(result.TryGetLocation(result.Diagnostics[0].Path, out _));
		Assert.True(result.TryGetLocation(result.Diagnostics[1], out var second));
		Assert.EndsWith("/argument[2]/@parameterName", second.Path);
	}

	[Theory]
	[InlineData("\"version\":", "\"\\uD800\":{},\"ver\\u0073ion\":", "")]
	[InlineData("\"shared\":", "\"\\uDC00\":[],\"shared\":", "Datasets[0].Binding")]
	public async Task InvalidEscapedKeyIsReportedAtItsParent(string original, string replacement, string path)
	{
		var result = await Read(Example("stores.rptj").Replace(original, replacement));
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal("FORMAT_CHARACTER", error.Code);
		Assert.Equal(path, error.Path);
		Assert.Equal(ReportDefinition.CurrentVersion, result.Version);
		Assert.True(result.TryGetLocation(error, out var location));
		Assert.True(location.IsApproximate);
		Assert.True(result.TryGetLocation("Datasets[0].Binding.Reference", out _));
	}

	[Theory]
	[InlineData("<card ", "ReportFooter.Items[1].Name", "/report/reportFooter/items")]
	[InlineData("<dataset ", "Datasets[1].Name", "/report/datasets")]
	public async Task UnknownXmlItemAndFollowingSiblingUseTheSameOrdinal(string tag, string path, string container)
	{
		var file = Example("stores.rptx").Replace(tag, "<unknown><nested/></unknown>" + tag);
		var result = await Read(file);
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal("FORMAT_UNKNOWN", error.Code);
		Assert.True(result.TryGetLocation(error, out var first));
		Assert.True(result.TryGetLocation(path, out var next));
		Assert.Equal(container + "/*[1]", first.Path);
		Assert.Equal(container + "/*[2]/@name", next.Path);
	}

	[Fact]
	public async Task EmptyXmlTextUsesTheOwningElement()
	{
		var result = await Read(Example("stores.rptx").Replace("A&amp;B &lt;预览&gt;", ""));
		Assert.True(result.Succeeded);
		Assert.Empty(result.Definition.Extensions[0].Value);
		Assert.True(result.TryGetLocation("Extensions[0].Value", out var location));
		Assert.Equal("/report/extensions/extension[1]", location.Path);
		Assert.True(location.IsApproximate);
	}

	[Fact]
	public async Task XmlOrderAndUnknownSubtreeDoNotConsumeValidSiblings()
	{
		var file = Example("stores.rptx").Replace("<title>门店日报</title>", "")
			.Replace("<datasets>", "<extra><title>忽略</title><sources/></extra><title>门店日报</title><datasets>");
		var result = await Read(file);
		Assert.Equal(["FORMAT_ORDER", "FORMAT_UNKNOWN"], result.Diagnostics.Select(d => d.Code));
		Assert.True(result.TryGetLocation(result.Diagnostics[0], out var location));
		Assert.Equal("/report/title", location.Path);
		Assert.True(result.TryGetLocation("Datasets[0].Binding.Reference", out _));
	}

	[Fact]
	public async Task AbsentPrecisionIsApproximateOnlyForTheDiagnostic()
	{
		var result = await Read(Example("stores.rptx").Replace(" precision=\"18\"", ""));
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal("FIELD_PRECISION", error.Code);
		Assert.Equal("Datasets[0].Schema.Fields[1].Precision", error.Path);
		Assert.False(result.TryGetLocation(error.Path, out _));
		Assert.True(result.TryGetLocation(error, out var location));
		Assert.True(location.IsApproximate);
		Assert.True(result.TryGetRelatedLocation(error, out var related));
		Assert.EndsWith("/field[2]/@type", related.Path);
	}

	[Fact]
	public async Task LocalDuplicatesKeepOriginalDeclaration()
	{
		var file = Example("stores.rptj").Replace("\"name\": \"amount\"", "\"name\": \"store\"");
		var result = await Read(file);
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal("DUPLICATE", error.Code);
		Assert.True(result.TryGetRelatedLocation(error, out var first));
		Assert.Equal("/datasets/0/fields/0/name", first.Path);
		Assert.Equal("Datasets[0].Schema.Fields[1].Name", error.Path);
	}
	#endregion
}
