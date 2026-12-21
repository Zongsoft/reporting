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
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Tests.Definitions;

public class QueryBindingTests
{
	#region 映射序列
	[Fact]
	public void BindingsOwnOrderedMappingsAndEnumerateTheirInputsOnce()
	{
		var source = new DataSourceDefinition("orders", driver: "mysql", reference: "catalog/sales-v2");
		var mappings = new List<QueryArgument> { new("Day", "date"), new("day", "date") };
		var request = new QueryRequest.Command("sales/daily");
		var query = new DatasetBinding.Query(source.Name, request, mappings);
		var shared = new DatasetBinding.Shared("shared/daily", 2, mappings);
		var calls = 0;
		var otherQuery = new DatasetBinding.Query(source.Name, request, ReadOnce());
		var otherShared = new DatasetBinding.Shared("shared/daily", 2, ReadOnce());
		mappings.Clear();

		Assert.Equal(2, calls);
		Assert.Equal("catalog/sales-v2", source.Reference);
		Assert.Equal(["Day", "day"], query.Arguments.Select(argument => argument.Name));
		Assert.Equal(["Day", "day"], shared.Arguments.Select(argument => argument.Name));
		Assert.Equal(query, otherQuery);
		Assert.Equal(query.GetHashCode(), otherQuery.GetHashCode());
		Assert.Equal(shared, otherShared);
		Assert.Equal(shared.GetHashCode(), otherShared.GetHashCode());
		Assert.NotEqual(query, new DatasetBinding.Query(source.Name, request, query.Arguments.Reverse()));
		Assert.Throws<ArgumentNullException>(() => new DatasetBinding.Shared("shared/daily", 1, [null!]));
		Assert.Throws<ArgumentException>(() => new DatasetBinding.Query("orders", request, [new("day", "a"), new("day", "b")]));

		IEnumerable<QueryArgument> ReadOnce()
		{
			calls++;

			foreach(var mapping in mappings)
				yield return mapping;
		}
	}

	[Fact]
	public void OmittedAndEmptyMappingsAlwaysProduceAnInitializedArray()
	{
		var request = new QueryRequest.Command("daily");
		var empty = default(ImmutableArray<QueryArgument>);

		foreach(var arguments in new[]
		{
			new DatasetBinding.Query("db", request).Arguments,
			new DatasetBinding.Query("db", request, null).Arguments,
			new DatasetBinding.Query("db", request, []).Arguments,
			new DatasetBinding.Query("db", request, empty).Arguments,
			new DatasetBinding.Shared("shared/daily", 1).Arguments,
			new DatasetBinding.Shared("shared/daily", 1, default).Arguments,
			new DatasetBinding.Shared("shared/daily", 1, []).Arguments,
			new DatasetBinding.Shared("shared/daily", 1, empty).Arguments,
		})
		{
			Assert.False(arguments.IsDefault);
			Assert.Empty(arguments);
		}
	}
	#endregion

	#region 绑定边界
	[Fact]
	public void ProjectionsAllowTargetTypedConstructionAndBindingEnforcesTheDescriptor()
	{
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("db", "mysql", "catalog/orders"));
		builder.Parameters.Add(new("amount", "Amount", FieldType.Decimal, true, false));
		var request = new QueryRequest.Command("daily");
		var arguments = new List<QueryArgument> { new("p", "amount") };
		builder.Datasets.Add(new("sales", new DatasetBinding.Query("db", request, arguments), ReportSamples.Schema));
		var report = builder.Build();
		var descriptor = new QueryDescriptor([new("p", FieldType.Decimal, false, precision: 3, scale: 1)], ReportSamples.Schema);
		var values = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["amount"] = 123.45m });

		Assert.Equal(123.45m, QueryBinder.ProjectQuery(new("db", request, arguments), values)["p"]);
		Assert.Equal(123.45m, QueryBinder.ProjectShared(new("shared/sales", 1, arguments), values)["p"]);
		Assert.Empty(QueryBinder.ProjectQuery(new("db", request, []), values));
		Assert.Throws<ArgumentException>(() => QueryBinder.ProjectQuery(new("db", new QueryRequest.TableOrView("sales"), arguments), values));
		Assert.Throws<ArgumentException>("parameters", () => QueryBinder.Bind(report, "sales", descriptor, values));
	}

	[Fact]
	public void UnknownDatasetReturnsABindingDiagnosticWithoutInventingAnIndex()
	{
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("sales", new DatasetBinding.Shared("shared/sales", 1), ReportSamples.Schema));
		var report = builder.Build();
		var descriptor = new QueryDescriptor([], ReportSamples.Schema);
		var diagnostic = Assert.Single(QueryBinder.Validate(report, "Sales", descriptor));

		Assert.Equal("DATASET", diagnostic.Code);
		Assert.Equal("Datasets", diagnostic.Path);
		Assert.Equal(ReportDiagnosticStage.Binding, diagnostic.Stage);
		Assert.Empty(QueryBinder.Validate(report, "sales", descriptor));
		var values = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?>());
		Assert.Throws<ArgumentException>("datasetName", () => QueryBinder.Bind(report, "Sales", descriptor, values));
	}

	[Fact]
	public void HostInputsCannotBypassAnUnmappedRequiredDeclaration()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("unused", "Unused", FieldType.String, true, true));
		builder.Parameters.Add(new("limit", "Limit", FieldType.Int64, false, false, 10L));
		builder.Datasets.Add(new("sales", new DatasetBinding.Shared("shared/sales", 2, [new("rows", "limit")]), ReportSamples.Schema));
		var report = builder.Build();
		var descriptor = new QueryDescriptor([new("rows", FieldType.Int64, false)], ReportSamples.Schema);
		var missing = new ParameterValues([], new Dictionary<string, object?>());

		Assert.Throws<ArgumentException>("parameters", () => QueryBinder.Bind(report, "sales", descriptor, missing));
		var host = new ParameterValues([new("unused", FieldType.String, true)], new Dictionary<string, object?> { ["unused"] = null });
		Assert.Equal(10L, Assert.Single(QueryBinder.Bind(report, "sales", descriptor, host)).Value);
		Assert.False(host.TryGetValue("limit", out _));
	}

	[Fact]
	public void RebindingAcrossDefinitionsPreservesExplicitValuesButDoesNotSubmitOldDefaults()
	{
		var builder = ReportSamples.Create();
		builder.Parameters.Add(new("region", "Region", FieldType.String, false, true, "old"));
		builder.Datasets.Add(new("sales", new DatasetBinding.Shared("shared/sales", 2, [new("area", "region")]), ReportSamples.Schema));
		var report = builder.Build();
		var absent = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?>());
		var explicitNull = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["region"] = null });
		var descriptor = new QueryDescriptor([new("area", FieldType.String, true)], ReportSamples.Schema);
		var edit = report.ToBuilder();
		edit.Parameters[0] = new("region", "Region", FieldType.String, false, true, "new");
		var updated = edit.Build();

		Assert.Equal("old", Assert.Single(QueryBinder.Bind(report, "sales", descriptor, absent)).Value);
		Assert.Equal("new", Assert.Single(QueryBinder.Bind(updated, "sales", descriptor, absent)).Value);
		Assert.Null(Assert.Single(QueryBinder.Bind(updated, "sales", descriptor, explicitNull)).Value);
		edit.Parameters[0] = new("region", "Region", FieldType.String, true, true);
		Assert.Throws<ArgumentException>("parameters", () => QueryBinder.Bind(edit.Build(), "sales", descriptor, absent));
		Assert.Null(Assert.Single(QueryBinder.Bind(edit.Build(), "sales", descriptor, explicitNull)).Value);
	}
	#endregion
}
