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
using System.Runtime.InteropServices;

using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Catalogs;

public class ReportManifestTests
{
	#region 固定向量
	private static readonly Guid _workspace = Guid.NewGuid();
	private static readonly Checksum _body = Checksum.Compute("SHA256", "report"u8);
	private static readonly Checksum _empty = Digest("BD81BE427987912D531169335A61EFD4BF2EEE993CC1A9D6DB5D1925027D5E72");
	private static readonly Checksum _pair = Digest("352232D2383E0306F3990E0E91FD9C936997DF3E74FF8F1B2239C0556FE41D70");
	private static readonly ReportManifest.Dependency _query = new(new(ReportManifest.Kind.Query, "S42"), Checksum.Compute("SHA256", "abc"u8));
	private static readonly ReportManifest.Dependency _function = new(new(ReportManifest.Kind.Function, "sales/合计", 3), Checksum.Compute("SHA256", "xyz"u8));
	private static readonly ReportManifest.Use _targets = new(["targets"], _query.Identity);
	private static readonly ReportManifest.Use _total = new(["total"], _function.Identity);

	private static Checksum Digest(string hex) => new("SHA256", System.Convert.FromHexString(hex));

	private static ReportManifest Restore(Checksum digest, ImmutableArray<ReportManifest.Dependency> dependencies,
		ImmutableArray<ReportManifest.Use> uses) => ReportManifest.Restore(_workspace, "daily", 3, "E1", _body, digest, dependencies, uses);

	[Fact]
	public void RestoresCanonicalEmptyAndMixedVectors()
	{
		var empty = Restore(_empty, [], []);
		Assert.Equal(_empty, empty.DependencyDigest);
		Assert.Empty(empty.Dependencies);
		Assert.Empty(empty.Uses);
		var manifest = Restore(_pair, [_function, _query], [_targets, _total]);
		Assert.Equal(_workspace, manifest.WorkspaceId);
		Assert.Equal("daily", manifest.ReportId);
		Assert.Equal(3, manifest.PublicationVersion);
		Assert.Equal("E1", manifest.EngineVersion);
		Assert.Equal(_pair, manifest.DependencyDigest);
		Assert.Equal(_body, manifest.DefinitionDigest);
		Assert.Equal(_query.Identity, manifest.Dependencies[0].Identity);
		Assert.Equal(_function.Identity, manifest.Dependencies[1].Identity);
		Assert.Equal(_function.Identity, manifest.Uses[1].Target);
		Assert.Equal("Function/sales/合计@3", _function.ToString());
		Assert.NotEqual(_query.Identity, new ReportManifest.Key(ReportManifest.Kind.Query, "s42"));
	}

	[Fact]
	public void PathsRetainSegmentBoundariesAndUseOrder()
	{
		var digest = Digest("8C28FFE731B05F10BA776E1A101D920191BC0D492AD7645692DD46DD63135EBA");
		var first = new ReportManifest.Use(["a/b", "c"], _query.Identity);
		var second = new ReportManifest.Use(["a", "b/c"], _query.Identity);
		var manifest = Restore(digest, [_query], [first, second]);
		Assert.Equal(["a/b", "c"], manifest.Uses[0].Path);
		Assert.Equal(["a", "b/c"], manifest.Uses[1].Path);
		Assert.Throws<InvalidDataException>(() => Restore(digest, [_query], [second, first]));
	}

	[Fact]
	public void TakesOwnershipOfExternalArrays()
	{
		string[] path = ["targets"];
		ReportManifest.Dependency[] dependencies = [_function, _query];
		ReportManifest.Use[] uses = [new(ImmutableCollectionsMarshal.AsImmutableArray(path), _query.Identity), _total];
		path[0] = "renamed";

		var manifest = Restore(_pair, ImmutableCollectionsMarshal.AsImmutableArray(dependencies), ImmutableCollectionsMarshal.AsImmutableArray(uses));
		dependencies[0] = _query;
		uses[0] = _total;

		Assert.Equal(_function.Identity, manifest.Dependencies[1].Identity);
		Assert.Equal("targets", Assert.Single(manifest.Uses[0].Path));
		Assert.Equal(_pair, Restore(_pair, manifest.Dependencies, manifest.Uses).DependencyDigest);
	}
	#endregion

	#region 编译与复核
	[Fact]
	public void CapturesOnlyActualDependenciesAndComparesFreshCompilation()
	{
		var state = new ReportPublisher.State(_workspace, "daily", 14, _body, 8);
		var plan = Compile(_body);
		var manifest = ReportManifest.Create(state, "E1", plan);
		Assert.Equal(9, manifest.PublicationVersion);
		Assert.Equal(state.DraftDigest, manifest.DefinitionDigest);
		Assert.Equal(plan.DependencyDigest, manifest.DependencyDigest);
		Assert.Equal(["S42", "builtin/compare", "catalog/logo"], manifest.Dependencies.Select(item => item.Identity.Id));
		Assert.Equal(["actual", "target", "comparison", "logo"], manifest.Uses.Select(item => item.Path[^1]));
		Assert.Equal(["Resources", "logo"], manifest.Uses[^1].Path);
		Assert.Equal(manifest.Uses[0].Target, manifest.Uses[1].Target);
		Assert.Equal(new ReportManifest.Key(ReportManifest.Kind.Resource, "catalog/logo", 4), manifest.Uses[^1].Target);

		var restored = ReportManifest.Restore(_workspace, "daily", 9, "E1", manifest.DefinitionDigest, manifest.DependencyDigest,
			[.. manifest.Dependencies.Reverse()], manifest.Uses);
		Assert.True(restored.Matches(Compile(_body)));
		Assert.False(restored.Matches(Compile(_pair)));
		Assert.False(restored.Matches(Compile(_body, true)));
	}

	private static ReportPlan Compile(Checksum digest, bool reverse = false)
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportSamples.Create();
		var source = new QueryCatalog.Source(new("catalog/orders", 7), "orders", "service", "1");
		var request = new QueryRequest.Command("Sales.Daily");
		var entry = QueryCatalog.Entry.ForQuery(source, "S42", request, new QueryDescriptor([], ReportSamples.Schema), digest);
		builder.Sources.Add(new("db", source.Driver, source.Key.Reference));
		builder.Datasets.Add(new(reverse ? "target" : "actual", new DatasetBinding.Query("db", request), ReportSamples.Schema));
		builder.Datasets.Add(new(reverse ? "actual" : "target", new DatasetBinding.Query("db", request), ReportSamples.Schema));
		builder.Calculations.Add(ReportDefinition.Calculation.Compare("comparison", "actual", "target"));
		builder.Resources.Add(new("unused", "image/png", new("catalog/unused", 4)));
		builder.Resources.Add(new("logo", "image/png", new("catalog/logo", 4)));
		builder.ReportHeader = new(50, [new ComponentDefinition.Image("headingLogo", new(0, 0, 20, 20), "logo", "Logo")]);
		builder.ReportFooter = new(50, [new ComponentDefinition.Image("footerLogo", new(0, 0, 20, 20), "logo", "Logo")]);
		var definition = builder.Build();
		var catalog = new QueryCatalog([entry]);
		var dependencies = new ReportCompiler.Dependencies(catalog.Resolve(definition, token), [ReportCompiler.Dependencies.Function.Compare],
			builder.Resources.Select(item => new ReportCompiler.Dependencies.Resource(item, _body)));
		var result = ReportCompiler.Compile(definition, dependencies, token);
		Assert.True(result.Succeeded);
		return result.Plan;
	}

	[Fact]
	public void PublicationVersionCannotWrap()
	{
		var state = new ReportPublisher.State(_workspace, "daily", 2, _body, int.MaxValue);
		Assert.Throws<OverflowException>(() => ReportManifest.Create(state, "E1", Compile(_body)));
	}
	#endregion

	#region 失败边界
	[Fact]
	public void RejectsInvalidHeaderAndDigestMetadata()
	{
		Assert.Throws<InvalidDataException>(() => ReportManifest.Restore(Guid.Empty, "daily", 1, "E1", _body, _empty, [], []));
		Assert.Throws<InvalidDataException>(() => ReportManifest.Restore(_workspace, "daily ", 1, "E1", _body, _empty, [], []));
		Assert.Throws<InvalidDataException>(() => ReportManifest.Restore(_workspace, "daily", 0, "E1", _body, _empty, [], []));
		Assert.Throws<InvalidDataException>(() => ReportManifest.Restore(_workspace, "daily", 1, " E1", _body, _empty, [], []));
		Assert.Throws<InvalidDataException>(() => ReportManifest.Restore(_workspace, "daily", 1, "E1", default, _empty, [], []));
		Assert.Throws<InvalidDataException>(() => Restore(new("sha256", _empty.Value.ToArray()), [], []));
		Assert.Throws<InvalidDataException>(() => Restore(new("SHA256", new byte[31]), [], []));
		Assert.Throws<InvalidDataException>(() => Restore(_empty, default, []));
		Assert.Throws<InvalidDataException>(() => Restore(_empty, [], default));
		Assert.Throws<InvalidDataException>(() => Restore(_empty, [null!], []));
		Assert.Throws<InvalidDataException>(() => Restore(_empty, [], [null!]));
	}

	[Fact]
	public void RejectsMissingUnusedDuplicateOrAlteredDependencies()
	{
		Assert.Throws<InvalidDataException>(() => Restore(_pair, [_query], [_targets, _total]));
		Assert.Throws<InvalidDataException>(() => Restore(_pair, [_query, _function], [_targets]));
		Assert.Throws<InvalidDataException>(() => Restore(_pair, [_query, _query, _function], [_targets, _total]));
		Assert.Throws<InvalidDataException>(() => Restore(_pair, [_query, _function], [_targets, _total, _targets]));
		Assert.Throws<InvalidDataException>(() => Restore(_pair, [_query, _function], [_total, _targets]));
		Assert.Throws<InvalidDataException>(() => Restore(_pair, [new(_query.Identity, _body), _function], [_targets, _total]));

		var other = new ReportManifest.Dependency(new(ReportManifest.Kind.Query, "other"), _query.Digest);
		var error = Assert.Throws<InvalidDataException>(() => Restore(_pair, [_query, other], [_targets, new(["targets"], other.Identity)]));
		Assert.Equal(Properties.Resources.Manifest_Invalid_Message, error.Message);
	}

	[Fact]
	public void RejectsUnknownKindsInvalidRevisionsAndInvalidUtf16()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => new ReportManifest.Key((ReportManifest.Kind)255, "Q"));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ReportManifest.Key(ReportManifest.Kind.Query, "Q", 0));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ReportManifest.Key(ReportManifest.Kind.Function, "F"));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ReportManifest.Key(ReportManifest.Kind.Resource, "R", -1));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Key(ReportManifest.Kind.Query, " S42"));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Key(ReportManifest.Kind.Query, "\uD800"));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Dependency(default, _body));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Dependency(_query.Identity, new("SHA256", new byte[31])));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use(["targets"], default));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use(default, _query.Identity));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use([], _query.Identity));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use([""], _query.Identity));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use(["\uDC00"], _query.Identity));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use(["a\0b"], _query.Identity));
	}

	[Fact]
	public void EnforcesCountDepthAndUtf8ByteLimits()
	{
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use([.. Enumerable.Repeat("s", 65)], _query.Identity));
		Assert.Throws<ArgumentException>(() => new ReportManifest.Use([new string('东', 6000)], _query.Identity));

		var count = Assert.Throws<InvalidDataException>(() => Restore(_empty, [_query], [.. Enumerable.Repeat(_targets, 4097)]));
		Assert.Equal(Properties.Resources.Manifest_Limit_Message, count.Message);
		var segment = new string('a', 16000);
		var uses = Enumerable.Range(1, 66).Select(i => new ReportManifest.Use([segment, $"p{i}"], _query.Identity));
		var total = Assert.Throws<InvalidDataException>(() => Restore(_empty, [_query], [.. uses]));
		Assert.Equal(Properties.Resources.Manifest_Limit_Message, total.Message);
	}
	#endregion
}
