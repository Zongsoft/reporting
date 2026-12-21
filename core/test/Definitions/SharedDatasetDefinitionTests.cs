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
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Tests.Definitions;

public class SharedDatasetDefinitionTests
{
	#region 声明与编辑
	[Fact]
	public void QueryBinderSeesOnlyPublishedParametersInTheirOwnOrder()
	{
		var builder = CreateBuilder();
		builder.Parameters.Add(new("kind", FieldType.String, false, canOmit: true));
		builder.Parameters.Add(new("day", FieldType.Date, false));
		builder.FromHost("region", "salesRegion");
		builder.Arguments.Add(new SharedDatasetDefinition.Argument.Parameter("date", "day"));
		builder.Arguments.Add(new SharedDatasetDefinition.Argument.Parameter("channel", "kind"));
		var definition = builder.Build();

		Assert.Same(definition.Descriptor, definition.Descriptor);
		Assert.Equal(["kind", "day"], definition.Descriptor.Parameters.Select(item => item.Name));
		Assert.Equal(["region", "date", "channel"], definition.Binding.Arguments.Select(item => item.Name));
		Assert.False(definition.Descriptor.TryGetParameter("region", out _));
		Assert.False(definition.Descriptor.TryGetParameter("date", out _));
		Assert.False(definition.Descriptor.TryGetParameter("channel", out _));

		var report = ReportSamples.Create();
		report.Parameters.Add(new("businessDay", "统计日", FieldType.Date, true, false));
		report.Datasets.Add(new("targets", new DatasetBinding.Shared("sales/targets", 2, [new("day", "businessDay")]), ReportSamples.Schema));
		var snapshot = report.Build();
		var date = new DateOnly(2026, 12, 16);
		var values = ParameterValues.Bind(snapshot.Parameters, new Dictionary<string, object?> { ["businessDay"] = date });
		var argument = Assert.Single(QueryBinder.Bind(snapshot, "targets", definition.Descriptor, values));

		Assert.Same(definition.Descriptor.Parameters[1], argument.Parameter);
		Assert.Equal(date, argument.Value);

		report.Datasets[0] = new("targets", new DatasetBinding.Shared("sales/targets", 2,
			[new("day", "businessDay"), new("region", "businessDay")]), ReportSamples.Schema);

		var error = Assert.Single(QueryBinder.Validate(report.Build(), "targets", definition.Descriptor));
		Assert.Equal(ReportDiagnostic.Codes.Binding.Target, error.Code);
		Assert.Equal("Datasets[0].Binding.Arguments[1].Name", error.Path);
	}

	[Fact]
	public void ANewDraftCannotChangeFrozenRulesOrFields()
	{
		var builder = CreateBuilder()
			.Map("date", new("day", FieldType.Date, false))
			.FromHost("region", "salesRegion")
			.Omit("channel");

		var first = builder.Build();
		var draft = first.ToBuilder();
		draft.Arguments[draft.GetArgumentIndex("channel")] = new SharedDatasetDefinition.Argument.Constant("channel", FieldType.String, "retail");
		draft.Fields.RemoveAt(1);
		draft.Title = "仅零售";
		var second = draft.Build();

		builder.Fields.Clear();
		builder.Parameters.Clear();
		draft.Arguments.Clear();

		Assert.Equal(ReportSamples.Schema, first.Descriptor.Schema);
		Assert.Single(second.Descriptor.Schema.Fields);
		Assert.Single(first.Descriptor.Parameters);
		Assert.Equal("day", Assert.Single(second.Descriptor.Parameters).Name);
		Assert.IsType<SharedDatasetDefinition.Argument.Omitted>(first.Binding.Arguments[2]);
		Assert.Equal("retail", Assert.IsType<SharedDatasetDefinition.Argument.Constant>(second.Binding.Arguments[2]).Value);
		Assert.Equal("salesRegion", Assert.IsType<SharedDatasetDefinition.Argument.Host>(first.Binding.Arguments[1]).Key);
		Assert.Equal("day", Assert.IsType<SharedDatasetDefinition.Argument.Parameter>(first.Binding.Arguments[0]).ParameterName);
		Assert.NotEqual(first.Title, second.Title);
		Assert.Equal(first.Binding.Request, second.Binding.Request);
		Assert.Equal(first.Binding.Source, second.Binding.Source);
		Assert.Equal(first.Binding.Driver, second.Binding.Driver);
	}

	[Fact]
	public void InvalidFluentCallsLeaveNoPartialChanges()
	{
		var builder = CreateBuilder();
		var request = builder.Request;

		Assert.Throws<ArgumentException>(() => builder.From("other/source", "bad driver", new QueryRequest.Command("other")));
		Assert.Throws<ArgumentNullException>(() => builder.From("other/source", "other", null!));
		Assert.Throws<ArgumentException>(() => builder.Map("invalid name", new("day", FieldType.Date, false)));
		Assert.Throws<ArgumentNullException>(() => builder.Map(null!));
		Assert.Throws<ArgumentNullException>(() => builder.Field(null!));
		Assert.Throws<ArgumentNullException>(() => SharedDatasetDefinition.CreateBuilder("targets", "目标", null!));

		Assert.Same(request, builder.Request);
		Assert.Equal("catalog/sales", builder.Source);
		Assert.Equal("http", builder.Driver);
		Assert.Empty(builder.Parameters);
		Assert.Empty(builder.Arguments);
		Assert.Equal(ReportSamples.Schema.Fields.AsEnumerable(), builder.Fields);
	}

	[Fact]
	public void TypedNullAndOmissionRemainDistinctAndLoggingExcludesValues()
	{
		var definition = SharedDatasetDefinition.CreateBuilder("restricted", "目标")
			.From("catalog/sales", "http", new QueryRequest.Script("sql", "privateBody"))
			.Constant("channel", FieldType.String, null)
			.Constant("code", FieldType.String, "privateValue")
			.FromHost("region", "privateRule")
			.Omit("category")
			.Field(new("unit", "区域", FieldType.String, false, FieldRole.Dimension))
			.Build();

		Assert.Empty(definition.Descriptor.Parameters);
		var fixedNull = Assert.IsType<SharedDatasetDefinition.Argument.Constant>(definition.Binding.Arguments[0]);
		Assert.Null(fixedNull.Value);
		Assert.Equal(FieldType.String, fixedNull.Type);
		Assert.IsType<SharedDatasetDefinition.Argument.Omitted>(definition.Binding.Arguments[3]);
		Assert.DoesNotContain("private", definition.ToString());
		Assert.DoesNotContain("private", definition.Binding.ToString());
		Assert.All(definition.Binding.Arguments, argument => Assert.DoesNotContain("private", argument.ToString()));
	}

	[Fact]
	public void ConstantsRequireAnImmutableScalarOfTheExactType()
	{
		var builder = CreateBuilder();

		Assert.Throws<ArgumentException>("value", () => builder.Constant("amount", FieldType.Decimal, 1L));
		Assert.Throws<ArgumentException>("value", () => builder.Constant("amount", FieldType.Int64, 1));
		Assert.Throws<ArgumentException>("value", () => builder.Constant("code", FieldType.String, new byte[4]));
		Assert.Throws<ArgumentOutOfRangeException>("type", () => builder.Constant("code", (FieldType)999, null));
		Assert.Throws<ArgumentException>(() => builder.FromHost("region", "user.region"));
		Assert.Empty(builder.Arguments);

		var definition = builder.Constant("total", FieldType.Decimal, 12.34m)
			.Constant("count", FieldType.Int64, 3L)
			.Constant("open", FieldType.Boolean, true)
			.Constant("businessDay", FieldType.Date, new DateOnly(2026, 12, 16))
			.Constant("start", FieldType.Instant, DateTimeOffset.UnixEpoch)
			.Build();

		Assert.Equal(5, definition.Binding.Arguments.Length);
	}
	#endregion

	#region 构造检查
	[Fact]
	public void MissingMembersAreReportedInOrderAndTheDraftCanBeRepaired()
	{
		var builder = SharedDatasetDefinition.CreateBuilder("targets", " ");
		Assert.False(builder.TryBuild(out var definition, out var diagnostics));
		Assert.Null(definition);
		Assert.Equal(["Title", "Binding.Source", "Binding.Driver", "Binding.Request", "Descriptor.Schema.Fields"],
			diagnostics.Select(error => error.Path));

		var error = Assert.Throws<SharedDatasetDefinitionException>(() => builder.Build());
		Assert.Equal(diagnostics.Select(issue => issue.Path), error.Diagnostics.Select(issue => issue.Path));

		builder.Title = "目标";
		builder.From("catalog/sales", "mysql", new QueryRequest.TableOrView("Targets")).Field(ReportSamples.Schema.Fields[0]);
		Assert.True(builder.TryBuild(out definition, out diagnostics));
		Assert.NotNull(definition);
		Assert.Empty(diagnostics);
		Assert.Empty(definition.Binding.Arguments);

		builder.Omit("channel");
		Assert.False(builder.TryBuild(out definition, out diagnostics));
		Assert.Equal("Binding.Arguments", Assert.Single(diagnostics).Path);
	}

	[Fact]
	public void DuplicateDeclaredInputsAndTargetsPointToTheFirstOccurrence()
	{
		var builder = CreateBuilder().Map(new("day", FieldType.Date, false)).Map("other", new("day", FieldType.Date, false));
		builder.Omit("day");

		Assert.Throws<InvalidOperationException>(() => builder.GetArgumentIndex("day"));
		Assert.Throws<KeyNotFoundException>(() => builder.GetArgumentIndex("DAY"));
		Assert.False(builder.TryBuild(out _, out var diagnostics));
		Assert.Contains(diagnostics, issue => issue.Path == "Descriptor.Parameters[1].Name" && issue.RelatedPath == "Descriptor.Parameters[0].Name");
		Assert.Contains(diagnostics, issue => issue.Path == "Binding.Arguments[2].Name" && issue.RelatedPath == "Binding.Arguments[0].Name");
	}

	[Fact]
	public void RequiresOneUseOfEveryPublicInputWithOrdinalNames()
	{
		var builder = CreateBuilder().Map("date", new("day", FieldType.Date, false));
		builder.Parameters.Add(new("Day", FieldType.Date, false));
		builder.Arguments.Add(new SharedDatasetDefinition.Argument.Parameter("prior", "day"));
		builder.Arguments.Add(new SharedDatasetDefinition.Argument.Parameter("next", "DAY"));

		Assert.False(builder.TryBuild(out _, out var diagnostics));
		Assert.Equal(["Binding.Arguments[1].ParameterName", "Binding.Arguments[2].ParameterName", "Descriptor.Parameters[1].Name"],
			diagnostics.Select(item => item.Path));
		Assert.Equal("Binding.Arguments[0].ParameterName", diagnostics[0].RelatedPath);
		Assert.Equal(ReportDiagnostic.Codes.Build.UnusedParameter, diagnostics[2].Code);

		builder.Arguments[1] = new SharedDatasetDefinition.Argument.Parameter("prior", "Day");
		builder.Arguments.RemoveAt(2);
		Assert.True(builder.TryBuild(out _, out _));
	}

	[Fact]
	public void NullEntriesAndInvalidFieldsHaveStablePaths()
	{
		var builder = CreateBuilder();
		builder.Parameters.Add(null!);
		builder.Arguments.Add(null!);
		builder.Fields.Add(null!);
		builder.Field(ReportSamples.Schema.Fields[0]);
		builder.Field(new("invalid", "金额", FieldType.Decimal, true, FieldRole.Measure, 3, 4));
		builder.Field(new("bad name", "", (FieldType)800, false, (FieldRole)700));

		Assert.False(builder.TryBuild(out var definition, out var diagnostics));
		Assert.Null(definition);
		Assert.Equal([
			"Descriptor.Parameters[0]", "Binding.Arguments[0]", "Descriptor.Schema.Fields[2]",
			"Descriptor.Schema.Fields[3].Name", "Descriptor.Schema.Fields[4].Scale",
			"Descriptor.Schema.Fields[5].Name", "Descriptor.Schema.Fields[5].Label", "Descriptor.Schema.Fields[5].Type", "Descriptor.Schema.Fields[5].Role",
		], diagnostics.Select(issue => issue.Path));
		Assert.Equal("Descriptor.Schema.Fields[0].Name", diagnostics[3].RelatedPath);
		Assert.Equal("Descriptor.Schema.Fields[4].Precision", diagnostics[4].RelatedPath);
	}
	#endregion

	private static SharedDatasetDefinition.Builder CreateBuilder() =>
		SharedDatasetDefinition.CreateBuilder("targets", "目标", ReportSamples.Schema)
			.From("catalog/sales", "http", new QueryRequest.Command("Sales.Targets.Daily"));
}
