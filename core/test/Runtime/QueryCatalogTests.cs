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
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Runtime;

public class QueryCatalogTests
{
	private static readonly QueryCatalog.Source _source = new(new("catalog/orders", 7), "orders", "mysql", "1.0");
	private static readonly QueryDescriptor _descriptor = new([], ReportSamples.Schema);
	private static readonly Checksum _digest = Checksum.Compute("SHA256", "mapping"u8);

	[Fact]
	public void ResolvesEachApprovalOnceInFirstUseOrder()
	{
		var first = QueryCatalog.Entry.ForQuery(_source, "Q1", new QueryRequest.Command("daily"), _descriptor, _digest);
		var second = QueryCatalog.Entry.ForQuery(_source, "Q2", new QueryRequest.Command("daily", 1), _descriptor, _digest);
		var unused = QueryCatalog.Entry.ForQuery(_source, "Q3", new QueryRequest.Command("monthly"), _descriptor, _digest);
		var entries = new List<QueryCatalog.Entry> { first, unused, second };
		var catalog = new QueryCatalog(entries);
		entries.Clear();

		var builder = ReportSamples.Create();
		builder.Sources.Add(new("db", "mysql", "catalog/orders"));
		builder.Sources.Add(new("alias", "mysql", "catalog/orders"));
		builder.Datasets.Add(new("external", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Datasets.Add(new("target", new DatasetBinding.Query("db", new QueryRequest.Command("daily", 1)), ReportSamples.Schema));
		builder.Datasets.Add(new("actual", new DatasetBinding.Query("db", new QueryRequest.Command("daily")), ReportSamples.Schema));
		builder.Datasets.Add(new("again", new DatasetBinding.Query("alias", new QueryRequest.Command("daily", 1)), ReportSamples.Schema));
		var report = builder.Build();
		var queries = catalog.Resolve(report, TestContext.Current.CancellationToken);

		Assert.Equal(2, queries.Length);
		Assert.Same(second.Dependency, queries[0]);
		Assert.Same(first.Dependency, queries[1]);
		Assert.Same(_descriptor, queries[1].Descriptor);
		Assert.Equal(queries.AsEnumerable(), new QueryCatalog([second, first]).Resolve(report, TestContext.Current.CancellationToken));
		Assert.True(catalog.TryGetEntry("Q2", out var found));
		Assert.Same(second, found);
		Assert.False(catalog.TryGetEntry("q2", out _));
		Assert.Throws<OperationCanceledException>(() => catalog.Resolve(report, new CancellationToken(true)));
	}

	[Fact]
	public void RejectsAmbiguousSelectionOrApproval()
	{
		var first = QueryCatalog.Entry.ForQuery(_source, "Q1", new QueryRequest.Command("daily"), _descriptor, _digest);
		var sameApproval = QueryCatalog.Entry.ForQuery(_source, "Q1", new QueryRequest.Command("other"), _descriptor, _digest);
		var updated = new QueryCatalog.Source(new("catalog/orders", 8), "orders", "mysql", "1.0");
		var sameRequest = QueryCatalog.Entry.ForQuery(updated, "Q2", new QueryRequest.Command("daily"), _descriptor, _digest);

		Assert.Throws<ArgumentException>("Queries[1].ApprovalId", () => new QueryCatalog([first, sameApproval]));
		Assert.Throws<ArgumentException>("Queries[1].Request", () => new QueryCatalog([first, sameRequest]));
		Assert.Throws<ArgumentException>(() => QueryCatalog.Entry.ForQuery(_source, "Q1", first.Request, _descriptor, default));
	}

	[Fact]
	public void ReportsMissingSourceAndMismatchedRequestsAtTheirUsages()
	{
		var command = QueryCatalog.Entry.ForQuery(_source, "Q1", new QueryRequest.Command("daily"), _descriptor, _digest);
		var table = QueryCatalog.Entry.ForQuery(_source, "Q2", new QueryRequest.TableOrView("daily", "dbo"), _descriptor, _digest);
		var script = QueryCatalog.Entry.ForQuery(_source, "Q3", new QueryRequest.Script("sql", "private"), _descriptor, _digest);
		var catalog = new QueryCatalog([command, table, script]);
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("db", "mysql", "catalog/orders"));
		builder.Sources.Add(new("other", "sqlite", "catalog/orders"));
		builder.Datasets.Add(new("unknown", new DatasetBinding.Query("absent", command.Request), ReportSamples.Schema));
		builder.Datasets.Add(new("driver", new DatasetBinding.Query("other", command.Request), ReportSamples.Schema));
		builder.Datasets.Add(new("command", new DatasetBinding.Query("db", new QueryRequest.Command("daily", 1)), ReportSamples.Schema));
		builder.Datasets.Add(new("table", new DatasetBinding.Query("db", new QueryRequest.TableOrView("daily")), ReportSamples.Schema));
		builder.Datasets.Add(new("script", new DatasetBinding.Query("db", new QueryRequest.Script("sql", "changed")), ReportSamples.Schema));
		builder.Datasets.Add(new("shared", new DatasetBinding.Shared("catalog/orders", 7), ReportSamples.Schema));
		var report = builder.Build();

		var error = Assert.Throws<ReportDefinitionException>(() => catalog.Resolve(report, TestContext.Current.CancellationToken));
		Assert.Equal([
			"Datasets[0].Binding.SourceName",
			"Datasets[1].Binding.Request",
			"Datasets[2].Binding.Request",
			"Datasets[3].Binding.Request",
			"Datasets[4].Binding.Request",
			"Datasets[5].Binding.Reference",
		], error.Diagnostics.Select(item => item.Path));
		Assert.DoesNotContain("private", script.ToString());
	}

	[Fact]
	public void ContractDigestCoversSourceRequestDescriptorAndPrivateMapping()
	{
		var original = Digest(_source);
		Assert.Equal(original, Digest(new(new("catalog/orders", 7), "orders", "mysql", "1.0")));
		Assert.NotEqual(original, Digest(new(new("catalog/orders", 8), "orders", "mysql", "1.0")));
		Assert.NotEqual(original, Digest(new(new("catalog/other", 7), "orders", "mysql", "1.0")));
		Assert.NotEqual(original, Digest(new(_source.Key, "other", "mysql", "1.0")));
		Assert.NotEqual(original, Digest(new(_source.Key, "orders", "mysql", "1.1")));
		Assert.NotEqual(original, Digest(new(_source.Key, "orders", "sqlite", "1.0")));
		Assert.NotEqual(original, Digest(_source, index: 1));
		Assert.NotEqual(original, Digest(_source, descriptor: new([new("date", FieldType.Date, false)], ReportSamples.Schema)));
		Assert.NotEqual(original, Digest(_source, digest: Checksum.Compute("SHA256", "changed"u8)));

		static Checksum Digest(QueryCatalog.Source source, int index = 0, QueryDescriptor? descriptor = null, Checksum? digest = null) =>
			QueryCatalog.Entry.ForQuery(source, "Q1", new QueryRequest.Command("daily", index), descriptor ?? _descriptor,
				digest ?? _digest).Dependency.Requirement.Digest;
	}
}
