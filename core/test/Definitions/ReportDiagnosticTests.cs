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
using System.Reflection;
using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

using Codes = Zongsoft.Reporting.Definitions.ReportDiagnostic.Codes;
using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Tests.Definitions;

public class ReportDiagnosticTests
{
	#region 诊断契约
	[Fact]
	public void CodesAreUniqueAndStagesKeepTheirValues()
	{
		Assert.Equal(0, (int)ReportDiagnosticStage.Build);
		Assert.Equal(1, (int)ReportDiagnosticStage.Validation);
		Assert.Equal(2, (int)ReportDiagnosticStage.Binding);
		Assert.Equal(3, (int)ReportDiagnosticStage.Format);
		Assert.Equal(0, (int)ReportDiagnosticSeverity.Warning);
		Assert.Equal(1, (int)ReportDiagnosticSeverity.Error);

		var codes = new HashSet<string>(StringComparer.Ordinal);

		foreach(var group in typeof(Codes).GetNestedTypes())
		{
			Assert.True(Enum.TryParse<ReportDiagnosticStage>(group.Name, out _));

			foreach(var field in group.GetFields(BindingFlags.Public | BindingFlags.Static))
			{
				var code = Assert.IsType<string>(field.GetRawConstantValue());
				Assert.Matches("^[A-Z]+(_[A-Z]+)*$", code);
				Assert.True(codes.Add(code), code);
			}
		}

		Assert.Equal(4, (int)ReportDiagnosticStage.Compilation);
		Assert.Equal(53, codes.Count);
	}

	[Fact]
	public void ErrorsAreSelectedBySeverityAndKeepIdentity()
	{
		// 首版没有警告规则，构造测试用的警告而不开放诊断构造函数。
		var warning = Assert.IsType<ReportDiagnostic>(Activator.CreateInstance(typeof(ReportDiagnostic),
			BindingFlags.Instance | BindingFlags.NonPublic, null,
			["NOTICE", ReportDiagnosticStage.Validation, ReportDiagnosticSeverity.Warning, "Title", "Notice", null], null));
		var first = Factory.Title();
		var second = Factory.Title();

		Assert.NotSame(first, second);
		Assert.Equal($"{first.Code} [{first.Path}] {first.Message}", first.ToString());
		Assert.False(ReportDiagnostic.HasErrors([]));
		Assert.False(ReportDiagnostic.HasErrors([warning]));
		Assert.True(ReportDiagnostic.HasErrors([warning, first, second]));
		Assert.Same(first, ReportDiagnostic.GetError([warning, first, second]));
		Assert.Throws<ArgumentException>("diagnostics", () => ReportDiagnostic.HasErrors(default));
	}
	#endregion

	#region 资源与格式
	[Fact]
	public void ResourceSetsHaveMatchingKeysAndFormatArguments()
	{
		var manager = Properties.Resources.ResourceManager;
		var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false);
		var chinese = manager.GetResourceSet(CultureInfo.GetCultureInfo("zh-Hans"), true, false);

		Assert.NotNull(neutral);
		Assert.NotNull(chinese);
		Assert.NotSame(neutral, chinese);
		Assert.Equal(neutral.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Order(StringComparer.Ordinal),
			chinese.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Order(StringComparer.Ordinal));

		foreach(DictionaryEntry entry in neutral)
		{
			var key = (string)entry.Key;
			var original = neutral.GetString(key);
			var translation = chinese.GetString(key);

			Assert.False(string.IsNullOrWhiteSpace(original), key);
			Assert.False(string.IsNullOrWhiteSpace(translation), key);
			Assert.Equal(CompositeFormat.Parse(original).MinimumArgumentCount, CompositeFormat.Parse(translation).MinimumArgumentCount);
			Assert.Equal(Arguments(original), Arguments(translation));
		}

		static IEnumerable<string> Arguments(string template) =>
			Regex.Matches(template, @"(?<!\{)\{(\d+)").Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal);
	}

	[Fact]
	public void AllFormatRulesHaveStableCodesAndLocalizedMessages()
	{
		var original = CultureInfo.CurrentUICulture;

		try
		{
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
			var chinese = Create();
			var messages = chinese.Select(item => item.Message).ToArray();
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
			var english = Create();

			Assert.Equal(21, english.Select(item => item.Code).Distinct().Count());
			Assert.Equal("FORMAT_VERSION_UNSUPPORTED", english[8].Code);
			Assert.Equal("Version", english[8].Path);
			Assert.Contains("0.10", english[8].Message);
			Assert.Contains("0.2", english[8].Message);
			Assert.Contains("0.10", chinese[8].Message);
			Assert.Equal(string.Empty, english[0].Path);
			Assert.Equal(Codes.Format.Incomplete, english[^1].Code);
			Assert.Equal(messages, chinese.Select(item => item.Message));

			for(int i = 0; i < english.Length; i++)
			{
				var item = english[i];
				Assert.Equal(ReportDiagnosticStage.Format, item.Stage);
				Assert.Equal(ReportDiagnosticSeverity.Error, item.Severity);
				Assert.StartsWith("FORMAT_", item.Code);
				Assert.Equal(item.Code, chinese[i].Code);
				Assert.Equal(item.Path, chinese[i].Path);
				Assert.NotEqual(item.Message, chinese[i].Message);
				Assert.DoesNotContain("{0}", item.Message);
				Assert.DoesNotContain("{0}", chinese[i].Message);
			}
		}
		finally
		{
			CultureInfo.CurrentUICulture = original;
		}

		static ReportDiagnostic[] Create() =>
		[
			Factory.FormatMismatch(), Factory.FormatEncoding(), Factory.FormatSyntax(), Factory.FormatRoot(),
			Factory.FormatNamespace("Name"), Factory.FormatVersionMissing(), Factory.FormatVersionInvalid(),
			Factory.FormatVersionConflict(), Factory.FormatVersionUnsupported(new(0, 10), new(0, 2)),
			Factory.FormatUnknown(""), Factory.FormatDuplicate("Name", "name"), Factory.FormatDuplicate(""),
			Factory.FormatRequired("Title", "title"), Factory.FormatEmptyCollection("Sections", "sections"),
			Factory.FormatChoice("Datasets[0].Binding"), Factory.FormatOrder("Title", "title"),
			Factory.FormatType("Name"), Factory.FormatLexical("Name"), Factory.FormatPrecision("Name"),
			Factory.FormatRange("Name"), Factory.FormatCharacter("Title"), Factory.FormatLimit(1048576),
			Factory.FormatNodeLimit("Sections", 50000), Factory.FormatDepthLimit("Sections", 64),
			Factory.FormatCollectionLimit("Sections", 1024), Factory.FormatTextLimit("Title", 256),
			Factory.FormatIncomplete(),
		];
	}

	[Fact]
	public void LocalIssuesRetainBothModelPaths()
	{
		var field = "Datasets[0].Schema.Fields[1]";
		var scale = Factory.FieldPrecision(field + ".Scale", field + ".Precision", ResultSchema.PrecisionError.ScaleExceedsPrecision);
		var other = Factory.FieldPrecision(field + ".Scale", field + ".Type", ResultSchema.PrecisionError.NotDecimal);
		var value = Factory.ParameterDefault("Parameters[0].DefaultValue", "Parameters[0].Required");
		var page = Factory.PageMargin("Sections[0].Page.MarginRight", "Sections[0].Page.Width");

		Assert.Equal(Codes.Build.FieldPrecision, scale.Code);
		Assert.Equal(field + ".Scale", scale.Path);
		Assert.Equal(field + ".Precision", scale.RelatedPath);
		Assert.NotEqual(other.Message, scale.Message);
		Assert.Equal(Codes.Build.ParameterDefault, value.Code);
		Assert.Equal(Codes.Build.PageMargin, page.Code);
		Assert.All(new[] { scale, other, value, page }, item => Assert.Equal(ReportDiagnosticStage.Build, item.Stage));
		Assert.Throws<ArgumentOutOfRangeException>("error", () => Factory.FieldPrecision(field, field, ResultSchema.PrecisionError.None));
	}
	#endregion

	#region 跨阶段检查
	[Fact]
	public void BindingPreservesValidationIssuesAtTheSameLocation()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("day", "统计日", FieldType.Date, false, false));
		builder.Datasets.Add(new("sales", new DatasetBinding.Shared("catalog/sales", 1, [new("date", "day")]), ReportSamples.Schema));
		var definition = builder.Build();
		var descriptor = new QueryDescriptor([new("date", FieldType.String, false), new("required", FieldType.Date, false)], ReportSamples.Schema);
		var issues = QueryBinder.Validate(definition, "sales", descriptor);

		Assert.Equal([Codes.Validation.OptionalMapping, Codes.Binding.Argument, Codes.Binding.MissingArgument], issues.Select(item => item.Code));
		Assert.Equal(ReportDiagnosticStage.Validation, issues[0].Stage);
		Assert.Equal(ReportDiagnosticStage.Binding, issues[1].Stage);
		Assert.Equal(ReportDiagnosticStage.Binding, issues[2].Stage);
		Assert.Equal("Datasets[0].Binding.Arguments[0].ParameterName", issues[0].Path);
		Assert.Equal(issues[0].Path, issues[1].Path);
		Assert.Equal("Parameters[0]", issues[0].RelatedPath);
		Assert.Equal(issues[0].RelatedPath, issues[1].RelatedPath);
		Assert.Equal("Descriptor.Parameters[1]", issues[2].RelatedPath);
		Assert.Equal(issues[0].Code, Assert.Single(ReportDefinitionValidator.Validate(definition)).Code);
	}
	#endregion
}
