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

using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Data.Drivers;

public class SharedDatasetBinderTests
{
	#region 夹具声明
	private static readonly QueryRequest _request = new QueryRequest.Command("targets", 1);
	private static readonly QueryCatalog.Source _source = new(new("catalog/sales", 7), "sales", "http", "1");
	private static readonly RevisionReference _shared = new("shared/targets", 2);
	private static readonly Checksum _digest = Checksum.Compute("SHA256", "private"u8);
	private static readonly SharedDatasetBinder.HostRule _region = new("salesRegion", 4, new("region", FieldType.String, false, length: 8));

	private static SharedDatasetDefinition.Builder Create() => SharedDatasetDefinition.CreateBuilder("targets", "Targets", ReportSamples.Schema)
		.From("catalog/sales", "http", _request);

	private static SharedDatasetDefinition.Builder Daily() => Create()
		.FromHost("region", "salesRegion")
		.Map("date", new("day", FieldType.Date, false))
		.Constant("channel", FieldType.String, "retail")
		.Omit("filter");

	private static QueryDescriptor Target(int length = 16) => new(
	[
		new("date", FieldType.Date, false),
		new("filter", FieldType.String, false, canOmit: true),
		new("channel", FieldType.String, true, canOmit: true, length: 8),
		new("region", FieldType.String, false, length: length),
	], ReportSamples.Schema);

	private static SharedDatasetBinder Compile(SharedDatasetDefinition definition, QueryDescriptor target, params SharedDatasetBinder.HostRule[] rules)
	{
		Assert.True(SharedDatasetBinder.TryCreate(definition, target, rules, out var binder, out var diagnostics));
		Assert.Empty(diagnostics);
		return binder;
	}

	private static ReportDefinition Report(int revision = 2, string? extra = null)
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("businessDay", "Date", FieldType.Date, false, false, new DateOnly(2026, 12, 16)));
		var arguments = new List<QueryArgument> { new("day", "businessDay") };

		if(extra != null)
			arguments.Add(new(extra, "businessDay"));

		builder.Datasets.Add(new("targets", new DatasetBinding.Shared(_shared.Reference, revision, arguments), ReportSamples.Schema));
		return builder.Build();
	}
	#endregion

	#region 绑定隔离
	[Fact]
	public void SharedInputsUseLocalParameterIdentityAndSourceOrder()
	{
		var binder = Compile(Daily().Build(), Target(), _region);
		var report = Report();
		var arguments = QueryBinder.Bind(report, "targets", binder.Descriptor, ParameterValues.Bind(report.Parameters, new Dictionary<string, object?>()));
		var inputs = binder.Bind(arguments, [new(_region, "east")]);

		Assert.Equal("day", Assert.Single(arguments).Parameter.Name);
		Assert.Equal(["date", "channel", "region"], inputs.Select(input => input.Parameter.Name));
		Assert.Same(binder.Target.Parameters[0], inputs[0].Parameter);
		Assert.Same(binder.Target.Parameters[2], inputs[1].Parameter);
		Assert.Equal(new DateOnly(2026, 12, 16), inputs[0].Value);
		Assert.Equal("retail", inputs[1].Value);
		Assert.Equal("east", inputs[2].Value);
		Assert.Equal("west", binder.Bind(arguments, [new(_region, "west")])[2].Value);
		Assert.Equal("east", inputs[2].Value);
		Assert.DoesNotContain("retail", binder.ToString());
		Assert.DoesNotContain("east", new SharedDatasetBinder.HostValue(_region, "east").ToString());

		var other = Compile(Daily().Build(), Target(), _region);
		Assert.Throws<ArgumentException>(() => other.Bind(arguments, [new(_region, "east")]));
		Assert.Throws<ArgumentException>(() => binder.Bind(default, [new(_region, "east")]));
		Assert.Throws<ArgumentException>(() => binder.Bind([], [new(_region, "east")]));
		Assert.Throws<ArgumentException>(() => binder.Bind(arguments));
		Assert.Throws<ArgumentException>(() => binder.Bind(arguments, [default]));
		Assert.Throws<ArgumentException>(() => binder.Bind(arguments, [new(_region, "too long!")]));
		Assert.Throws<ArgumentException>(() => binder.Bind(arguments, [new(_region, 5L)]));
		Assert.Throws<ArgumentException>(() => binder.Bind(arguments, [new(new(_region.Key, _region.Revision, _region.Output), "east")]));
		Assert.Throws<ArgumentException>(() => binder.Bind([new(binder.Target.Parameters[2], "other")], [new(_region, "east")]));
	}

	[Fact]
	public void HostRulesAreCopiedAndReorderedByTarget()
	{
		var unit = new SharedDatasetBinder.HostRule("salesUnit", 3, new("unit", FieldType.String, false, length: 8));
		SharedDatasetBinder.HostRule[] rules = [unit, _region];
		var definition = Create().FromHost("unit", unit.Key).FromHost("region", _region.Key).Build();
		var target = new QueryDescriptor([_region.Output, unit.Output], ReportSamples.Schema);
		var binder = Compile(definition, target, rules);
		rules[0] = _region;

		Assert.Same(_region, binder.Rules[0]);
		Assert.Same(unit, binder.Rules[1]);
		Assert.Throws<ArgumentException>(() => binder.Bind([], [new(unit, "u1"), new(_region, "east")]));
		Assert.Equal("u1", binder.Bind([], [new(_region, "east"), new(unit, "u1")])[1].Value);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(65)]
	public void SparseInputsRemainDistinctFromExplicitNull(int count)
	{
		var builder = Create();
		var targets = new List<QueryDescriptor.Parameter>();

		for(int i = 0; i < count; i++)
		{
			var optional = new QueryDescriptor.Parameter("opt" + i, FieldType.String, true, canOmit: true);
			targets.Add(optional);
			builder.Map(optional);
		}

		builder.Map("name", new("required", FieldType.String, false, length: 4)).Constant("empty", FieldType.String, null);
		targets.Insert(0, new("name", FieldType.String, false, length: 8));
		targets.Add(new("empty", FieldType.String, true));
		var binder = Compile(builder.Build(), new(targets, ReportSamples.Schema));
		var required = new QueryBinder.Argument(binder.Descriptor.Parameters[^1], "ok");
		var explicitNull = new QueryBinder.Argument(binder.Descriptor.Parameters[0], null);

		Assert.Throws<ArgumentException>(() => binder.Bind([required, explicitNull]));
		Assert.Throws<ArgumentException>(() => binder.Bind([explicitNull, explicitNull]));
		Assert.Throws<ArgumentException>(() => binder.Bind([new(required.Parameter, "oversize")]));
		Assert.Throws<ArgumentException>(() => binder.Bind([new(required.Parameter, "large")]));
		var omitted = binder.Bind([required]);
		var present = binder.Bind([explicitNull, required]);
		Assert.Equal(["name", "empty"], omitted.Select(item => item.Parameter.Name));
		Assert.Equal(["name", "opt0", "empty"], present.Select(item => item.Parameter.Name));
		Assert.Equal("ok", present[0].Value);
		Assert.Null(present[1].Value);
		Assert.Null(present[2].Value);
	}
	#endregion

	#region 发布检查
	[Fact]
	public void RejectsMissingAndIncompatibleRulesAndSchemaDriftInOrder()
	{
		var definition = Daily().Omit("removed").Build();
		var schema = new ResultSchema([ReportSamples.Schema.Fields[0], new("amount", "Amount", FieldType.Decimal, false, FieldRole.Detail, 17, 2)]);
		var target = new QueryDescriptor(
		[
			new("date", FieldType.String, false),
			new("filter", FieldType.String, false),
			new("channel", FieldType.String, false, length: 3),
			new("region", FieldType.String, false),
			new("newField", FieldType.String, true, canOmit: true),
		], schema);

		Assert.False(SharedDatasetBinder.TryCreate(definition, target, [], out var binder, out var errors));
		Assert.Null(binder);
		Assert.Equal([
			"Binding.Arguments[0].Key",
			"Descriptor.Parameters[0]",
			"Binding.Arguments[2].Value",
			"Binding.Arguments[3]",
			"Binding.Arguments[4].Name",
			"Binding.Arguments",
			"Descriptor.Schema.Fields[1].Precision",
		], errors.Select(error => error.Path));
		Assert.Equal("Descriptor.Parameters[4]", errors[5].RelatedPath);
	}

	[Fact]
	public void RejectsDuplicateUnusedWrongAndOverwideHostRules()
	{
		var definition = Daily().Build();
		var target = Target();

		Assert.False(SharedDatasetBinder.TryCreate(definition, target, [_region, _region], out _, out _));
		Assert.False(SharedDatasetBinder.TryCreate(definition, target, [_region, new("x", 1, target.Parameters[0])], out _, out _));
		Assert.False(SharedDatasetBinder.TryCreate(definition, target, [new("other", 4, _region.Output)], out _, out _));
		Assert.False(SharedDatasetBinder.TryCreate(definition, target, [new("salesRegion", 4, new("region", FieldType.String, false))], out _, out _));
		Assert.False(SharedDatasetBinder.TryCreate(definition, target, [new("salesRegion", 4, new("region", FieldType.String, true, length: 4))], out _, out _));
		Assert.False(SharedDatasetBinder.TryCreate(definition, target, [new("salesRegion", 4, new("region", FieldType.String, false, true, 4))], out _, out _));
	}

	[Theory]
	[InlineData(7, 1, true)]
	[InlineData(8, 2, true)]
	[InlineData(8, 1, false)]
	[InlineData(7, 3, false)]
	[InlineData(null, null, false)]
	public void DecimalContractMustFitBothIntegerAndFractionalRanges(int? precision, int? scale, bool expected)
	{
		var definition = Create().Map(new("amount", FieldType.Decimal, false, precision: (byte?)precision, scale: (byte?)scale)).Build();
		var target = new QueryDescriptor([new("amount", FieldType.Decimal, false, precision: 8, scale: 2)], ReportSamples.Schema);
		Assert.Equal(expected, SharedDatasetBinder.TryCreate(definition, target, [], out _, out _));
	}
	#endregion

	#region 目录装配
	[Theory]
	[InlineData("region")]
	[InlineData("channel")]
	[InlineData("filter")]
	public void ReportsCannotOverridePrivateInputs(string name)
	{
		var binder = Compile(Daily().Build(), Target(), _region);
		var entry = QueryCatalog.Entry.ForShared(_shared, _source, "S42", _request, binder, _digest);
		var dependencies = new ReportCompiler.Dependencies([entry.Dependency]);
		var result = ReportCompiler.Compile(Report(extra: name), dependencies, TestContext.Current.CancellationToken);

		Assert.False(result.Succeeded);
		Assert.Equal("Datasets[0].Binding.Arguments[1].Name", Assert.Single(result.Diagnostics).Path);
		Assert.Same(binder, entry.Binder);
		Assert.Null(entry.Dependency.Request);
		Assert.Null(entry.Dependency.SourceReference);
		Assert.Null(entry.Dependency.Driver);
	}

	[Fact]
	public void CatalogRequiresExactRevisionAndRequest()
	{
		var binder = Compile(Daily().Build(), Target(), _region);
		var entry = QueryCatalog.Entry.ForShared(_shared, _source, "S42", _request, binder, _digest);
		var catalog = new QueryCatalog([entry]);
		Assert.Same(entry.Dependency, Assert.Single(catalog.Resolve(Report(), TestContext.Current.CancellationToken)));
		var error = Assert.Throws<ReportDefinitionException>(() => catalog.Resolve(Report(3), TestContext.Current.CancellationToken));
		Assert.Equal("Datasets[0].Binding.Revision", Assert.Single(error.Diagnostics).Path);
		Assert.Throws<ArgumentException>("request", () => QueryCatalog.Entry.ForShared(_shared, _source, "S43", new QueryRequest.Command("targets"), binder, _digest));
		Assert.Throws<ArgumentException>("source", () => QueryCatalog.Entry.ForShared(_shared, new(new("other", 7), "sales", "http", "1"), "S43", _request, binder, _digest));
	}

	[Fact]
	public void SharedDigestDetectsChangesBehindAnUnchangedPublicDescriptor()
	{
		var definition = Daily().Build();
		var original = Digest(definition, Target(), _region);
		Assert.Equal(original, Digest(Daily().Build(), Target(), new(_region.Key, _region.Revision, _region.Output)));
		Assert.NotEqual(original, Digest(definition, Target(17), _region));
		Assert.NotEqual(original, Digest(definition, Target(), new(_region.Key, 5, _region.Output)));
		Assert.NotEqual(original, Digest(definition, Target(), new(_region.Key, 4, new("region", FieldType.String, false, length: 7))));

		var editor = definition.ToBuilder();
		var index = editor.GetArgumentIndex("channel");
		editor.Arguments[index] = new SharedDatasetDefinition.Argument.Constant("channel", FieldType.String, null);
		var empty = Digest(editor.Build(), Target(), _region);
		Assert.NotEqual(original, empty);
		editor.Arguments[index] = new SharedDatasetDefinition.Argument.Omitted("channel");
		Assert.NotEqual(empty, Digest(editor.Build(), Target(), _region));

		static Checksum Digest(SharedDatasetDefinition definition, QueryDescriptor target, SharedDatasetBinder.HostRule rule)
		{
			var binder = Compile(definition, target, rule);
			var entry = QueryCatalog.Entry.ForShared(_shared, _source, "S42", _request, binder, _digest);
			return entry.Dependency.Requirement.Digest;
		}
	}
	#endregion
}
