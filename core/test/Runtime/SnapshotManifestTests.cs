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

using System.Text.Json;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Tests.Runtime;

public class SnapshotManifestTests
{
	#region 私有变量
	private readonly Guid _workspace = Guid.NewGuid();
	private readonly Guid _run = Guid.NewGuid();
	private readonly Guid _snapshot = Guid.NewGuid();
	private readonly ResultSchema _schema = new([new("price", "Price", FieldType.Decimal, false, FieldRole.Measure, 12, 2)]);
	#endregion

	#region 逻辑清单
	[Fact]
	public void NonemptyManifestRoundTripsWithNamingPolicies()
	{
		var manifest = this.Create([new("sales", _schema, 17), new("Sales", _schema, 0)]);

		foreach(var options in new[] { JsonSerializerOptions.Default, JsonSerializerOptions.Web,
			new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower } })
		{
			var json = JsonSerializer.SerializeToUtf8Bytes(manifest, options);
			var copy = JsonSerializer.Deserialize<SnapshotManifest>(json, options);
			Assert.NotNull(copy);
			Assert.True(copy == manifest);
			Assert.Equal(manifest.GetHashCode(), copy.GetHashCode());
			Assert.True(copy.TryGetResult("sales", out var sales));
			Assert.True(copy.TryGetResult("Sales", out var empty));
			Assert.False(copy.TryGetResult("SALES", out _));
			Assert.Same(copy.Results[0], sales);
			Assert.True(sales == manifest.Results[0]);
			Assert.Equal(sales.GetHashCode(), manifest.Results[0].GetHashCode());
			Assert.True(sales.Schema.TryGetField("price", out var price));
			Assert.Equal(_schema.Fields[0], price);
			Assert.Equal(17, sales.RowCount);
			Assert.Equal(0, empty.RowCount);
		}
	}

	[Fact]
	public void EqualityIncludesIdentityOrderAndSchema()
	{
		var first = new SnapshotResult("sales", _schema, 17);
		var second = new SnapshotResult("totals", _schema, 1);
		var manifest = this.Create([first, second]);
		Assert.True(manifest != this.Create([second, first]));
		Assert.True(manifest != this.Create([first]));
		Assert.True(manifest != new SnapshotManifest(_workspace, Guid.NewGuid(), _snapshot, "stores", 3, manifest.Results));
		Assert.True(first != new SnapshotResult("Sales", _schema, 17));
		Assert.True(first != new SnapshotResult("sales", _schema, 18));
		Assert.True(first != new SnapshotResult("sales", new([new("price", "Price", FieldType.Decimal, true, FieldRole.Measure, 12, 2)]), 17));
		Assert.Empty(this.Create([]).Results);
	}

	[Fact]
	public void RejectsInvalidIdentityResultsAndNames()
	{
		Assert.Throws<ArgumentException>(() => new SnapshotManifest(default, _run, _snapshot, "stores", 1, []));
		Assert.Throws<ArgumentException>(() => new SnapshotManifest(_workspace, default, _snapshot, "stores", 1, []));
		Assert.Throws<ArgumentException>(() => new SnapshotManifest(_workspace, _run, default, "stores", 1, []));
		Assert.Throws<ArgumentException>(() => new SnapshotManifest(_workspace, _run, _snapshot, " ", 1, []));
		Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotManifest(_workspace, _run, _snapshot, "stores", 0, []));
		Assert.Throws<ArgumentException>(() => this.Create(default));
		Assert.Throws<ArgumentNullException>(() => this.Create([null!]));
		Assert.Throws<ArgumentException>(() => this.Create([new("sales", _schema, 0), new("sales", _schema, 3)]));
		Assert.Throws<ArgumentException>(() => new SnapshotResult("9x", _schema, 0));
		Assert.Throws<ArgumentException>(() => new SnapshotResult(new string('a', 65), _schema, 0));
		Assert.Throws<ArgumentNullException>(() => new SnapshotResult("x", null!, 0));
		Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotResult("x", _schema, -1));
	}
	#endregion

	#region 候选标识
	[Fact]
	public void CandidateKeySeparatesAttemptsAndRejectsDefaultValues()
	{
		var key = new ISnapshotStore.Key(_workspace, _run, 1, _snapshot);
		var copy = new ISnapshotStore.Key(_workspace, _run, 1, _snapshot);
		Assert.True(key == copy);
		Assert.Equal(key.GetHashCode(), copy.GetHashCode());
		Assert.True(key != new ISnapshotStore.Key(_workspace, _run, 2, _snapshot));
		Assert.Throws<ArgumentException>(default(ISnapshotStore.Key).Validate);
		Assert.Throws<ArgumentException>(() => new ISnapshotStore.Key(default, _run, 1, _snapshot));
		Assert.Throws<ArgumentException>(() => new ISnapshotStore.Key(_workspace, default, 1, _snapshot));
		Assert.Throws<ArgumentException>(() => new ISnapshotStore.Key(_workspace, _run, 1, default));
		Assert.Throws<ArgumentOutOfRangeException>(() => new ISnapshotStore.Key(_workspace, _run, 0, _snapshot));
	}
	#endregion

	#region 辅助方法
	private SnapshotManifest Create(ImmutableArray<SnapshotResult> results) => new(_workspace, _run, _snapshot, "stores", 3, results);
	#endregion
}
