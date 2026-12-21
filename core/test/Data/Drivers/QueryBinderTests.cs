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
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Data.Drivers;

public class QueryBinderTests
{
	private static readonly DatasetBinding.Query _query = new("orders", new QueryRequest.Command("daily"),
		[new QueryArgument("day", "date")]);
	private static readonly ParameterBinding _date = new("date", FieldType.Date);

	[Fact]
	public void OnlyMappedParametersReachTheDriver()
	{
		var today = new DateOnly(2026, 12, 16);
		var input = new Dictionary<string, object?> { ["date"] = today, ["unused"] = 42L, ["unknown"] = true };
		var parameters = new ParameterValues([_date, new("unused", FieldType.Int64)], input);
		input["date"] = "invalid";
		var arguments = QueryBinder.ProjectQuery(_query, parameters);
		Assert.Single(arguments);
		Assert.Equal(today, arguments["day"]);
		Assert.False(parameters.TryGetValue("unknown", out _));
	}

	[Fact]
	public void ParameterNamesAreCaseSensitiveEvenForCaseInsensitiveInput()
	{
		var input = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["Date"] = DateOnly.MinValue };
		var parameters = new ParameterValues([_date, new("Date", _date.Type)], input);
		Assert.True(parameters.TryGetValue("Date", out _));
		Assert.Throws<ArgumentException>(() => QueryBinder.ProjectQuery(_query, parameters));
		Assert.Empty(QueryBinder.ProjectQuery(new(_query.SourceName, _query.Request, []), parameters));
	}

	[Fact]
	public void MissingParametersAndDuplicateArgumentsFail()
	{
		var missing = new ParameterValues([_date], new Dictionary<string, object?>());
		Assert.Throws<ArgumentException>(() => QueryBinder.ProjectQuery(_query, missing));
		Assert.Throws<ArgumentException>(() => new DatasetBinding.Query(_query.SourceName, _query.Request, [.. _query.Arguments, .. _query.Arguments]));
		var parameters = new ParameterValues([new(_date.Name, _date.Type, nullable: true)], new Dictionary<string, object?> { ["date"] = null });
		Assert.Null(QueryBinder.ProjectQuery(_query, parameters)["day"]);
	}

	[Fact]
	public void OnlyDeclaredDatesAreParsedBeforeMapping()
	{
		var input = new Dictionary<string, object?> { ["date"] = "2024-02-29" };
		var date = new ParameterValues([_date], input);
		var text = new ParameterValues([new(_date.Name, FieldType.String)], input);
		Assert.Equal(new DateOnly(2024, 2, 29), QueryBinder.ProjectQuery(_query, date)["day"]);
		Assert.Equal("2024-02-29", QueryBinder.ProjectQuery(_query, text)["day"]);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("invalid")]
	[InlineData("2025-02-29")]
	[InlineData("12/16/2026")]
	[InlineData("2026-12-16T00:00:00Z")]
	public void InvalidDateFailsBeforeTheDriver(string? value)
	{
		var input = new Dictionary<string, object?> { ["date"] = value };
		Assert.Throws<ArgumentException>(() => new ParameterValues([_date], input));
	}

	[Fact]
	public void InvalidDeclarationsAndIncompatibleValuesFail()
	{
		var input = new Dictionary<string, object?> { ["date"] = DateOnly.MinValue };
		Assert.Throws<ArgumentException>(() => new ParameterValues([_date, _date], input));
		Assert.Throws<ArgumentException>(() => new ParameterValues([new(_date.Name, (FieldType)99)], input));
		Assert.Throws<ArgumentException>(() => new ParameterValues([new(_date.Name, FieldType.Instant)], input));
	}

	#region 编译映射
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void CompiledMappingsPreserveTargetOrdinalsAndBindLocalParameters(bool shared)
	{
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("orders", "mysql", "catalog/orders"));
		builder.Parameters.Add(new("region", "Region", FieldType.String, false, true, "E"));
		builder.Parameters.Add(new("unused", "Unused", FieldType.Int64, false, false));
		builder.Parameters.Add(new("date", "Date", FieldType.Date, true, false));
		QueryArgument[] inputs = [new("area", "region"), new("day", "date")];
		DatasetBinding binding = shared ? new DatasetBinding.Shared("shared/data", 2, inputs) :
			new DatasetBinding.Query(_query.SourceName, _query.Request, inputs);
		builder.Datasets.Add(new("sales", binding, ReportSamples.Schema));

		var definition = builder.Build();
		var diagnostics = ReportDefinitionValidator.Validate(definition).ToBuilder();
		var original = Describe();
		var mappings = QueryBinder.Compile(definition, 0, original, diagnostics);
		Assert.Empty(diagnostics);
		Assert.Equal([(1, 2), (3, 0)], mappings);

		var local = Describe();
		var values = new Dictionary<string, object?> { ["region"] = null, ["date"] = "2026-12-16" };
		var parameters = ParameterValues.Bind(definition.Parameters, values);
		var arguments = QueryBinder.Bind(definition, local, mappings, parameters);
		Assert.Equal(2, arguments.Length);
		Assert.Same(local.Parameters[1], arguments[0].Parameter);
		Assert.NotSame(original.Parameters[1], arguments[0].Parameter);
		Assert.Equal(new DateOnly(2026, 12, 16), arguments[0].Value);
		Assert.Same(local.Parameters[3], arguments[1].Parameter);
		Assert.Null(arguments[1].Value);

		values.Remove("region");
		parameters = ParameterValues.Bind(definition.Parameters, values);
		Assert.Equal("E", QueryBinder.Bind(definition, local, mappings, parameters)[1].Value);
		values["region"] = "East";
		parameters = ParameterValues.Bind(definition.Parameters, values);
		Assert.Throws<ArgumentException>("parameters", () => QueryBinder.Bind(definition, local, mappings, parameters));

		static QueryDescriptor Describe() => new(
		[
			new("skip", FieldType.Int64, false, canOmit: true),
			new("day", FieldType.Date, false),
			new("count", FieldType.Int64, true, canOmit: true),
			new("area", FieldType.String, true, length: 1),
		], ReportSamples.Schema);
	}

	[Fact]
	public void CompilationAppendsOnlyBindingDiagnosticsAtTheCurrentUse()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("date", "Date", FieldType.Date, true, false));
		builder.Datasets.Add(new("first", new DatasetBinding.Shared("source", 1, [new("day", "date")]), ReportSamples.Schema));
		builder.Datasets.Add(new("second", new DatasetBinding.Shared("source", 1, [new("day", "Date"), new("extra", "date")]), ReportSamples.Schema));
		var definition = builder.Build();
		var diagnostics = ReportDefinitionValidator.Validate(definition).ToBuilder();
		var error = Assert.Single(diagnostics);
		var descriptor = new QueryDescriptor([new("day", FieldType.Date, false)], ReportSamples.Schema);

		Assert.Single(QueryBinder.Compile(definition, 0, descriptor, diagnostics));
		Assert.Empty(QueryBinder.Compile(definition, 1, descriptor, diagnostics));
		Assert.Same(error, diagnostics[0]);
		Assert.Equal(ReportDiagnosticStage.Validation, error.Stage);
		Assert.Equal("Datasets[1].Binding.Arguments[0].ParameterName", error.Path);
		Assert.Equal(2, diagnostics.Count);
		Assert.Equal(ReportDiagnosticStage.Binding, diagnostics[1].Stage);
		Assert.Equal("Datasets[1].Binding.Arguments[1].Name", diagnostics[1].Path);
		var independent = QueryBinder.Validate(definition, "second", descriptor);
		Assert.Equal(independent.Select(item => item.Code), diagnostics.Select(item => item.Code));
	}
	#endregion
}
