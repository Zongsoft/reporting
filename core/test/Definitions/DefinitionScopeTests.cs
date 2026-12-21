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

using Zongsoft.Reporting.Definitions;

using static Zongsoft.Reporting.Tests.Definitions.DefinitionFileTests;

namespace Zongsoft.Reporting.Tests.Definitions;

public class DefinitionScopeTests
{
	[Fact]
	public async Task DefaultBranchWaitsForTypeAndDoesNotLeakIntoTheNextParameter()
	{
		var file = Example("snapshotView.rptj").Replace("\"datasets\":", """
			"parameters": [
			  { "defaultValue": { "literal": "0" }, "name": "number", "label": "数量", "required": false, "nullable": false, "type": "int64" },
			  { "defaultValue": { "isNull": true }, "name": "nil", "label": "空值", "required": false, "nullable": true, "type": "string" },
			  { "name": "missing", "label": "未指定", "type": "string", "required": false, "nullable": true },
			  { "defaultValue": { "literal": "" }, "name": "empty", "label": "空串", "required": false, "nullable": false, "type": "string" }
			],
			"datasets":
			""");
		var result = await Read(file);
		Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
		var parameters = result.Definition.Parameters;
		Assert.Equal(0L, parameters["number"].DefaultValue);
		Assert.True(parameters["nil"].HasDefaultValue);
		Assert.Null(parameters["nil"].DefaultValue);
		Assert.False(parameters["missing"].HasDefaultValue);
		Assert.Equal("", parameters["empty"].DefaultValue);
		Assert.False(result.TryGetLocation("Parameters[2].DefaultValue", out _));
		Assert.True(result.TryGetLocation("Parameters[1].DefaultValue", out var location));
		Assert.Equal("/parameters/1/defaultValue/isNull", location.Path);
	}

	[Theory]
	[InlineData("json")]
	[InlineData("xml")]
	public async Task ConsecutiveComponentsOwnIndependentBounds(string name)
	{
		Assert.True(ReportDefinitionFormat.TryGet(name, out var format));
		var builder = ReportSamples.Create();
		var first = new ComponentDefinition.Bounds(3, 4, 25, 8);
		var second = new ComponentDefinition.Bounds(0, 0, 7, 1);
		var third = new ComponentDefinition.Bounds(0, 15, 22, 6);
		builder.ReportHeader = new(24, [
			new ComponentDefinition.Line("first", first, "#000000"),
			new ComponentDefinition.Line("second", second, "#333333"),
			new ComponentDefinition.TextBox("third", third, new ReportValue<string>.Literal("")),
		]);
		var bytes = await Write(builder.Build(), format);
		var result = await ReportDefinitionReader.ReadAsync(new MemoryStream(bytes), TestContext.Current.CancellationToken);
		Assert.True(result.Succeeded);
		var items = result.Definition.ReportHeader!.Items;
		Assert.Equal(first, items[0].Box);
		Assert.Equal(second, items[1].Box);
		Assert.Equal(third, items[2].Box);
	}

	[Fact]
	public async Task BrokenChildDoesNotInvalidateIndependentSiblings()
	{
		var file = Example("snapshotView.rptj").Replace("\"width\": 180000, \"height\": 10000", "\"height\": 10000");
		var result = await Read(file);
		var error = Assert.Single(result.Diagnostics);
		Assert.Equal("FORMAT_REQUIRED", error.Code);
		Assert.Equal("Sections[0].Body.Items[0].Box.Width", error.Path);
		Assert.False(result.TryGetLocation(error.Path, out _));
		Assert.True(result.TryGetLocation("Sections[0].Body.Items[1].Box.Width", out var next));
		Assert.EndsWith("/1/table/box/width", next.Path);
	}
}
