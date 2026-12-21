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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Rendering;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Subscriptions.Channels;
using Zongsoft.Reporting.Subscriptions.Scheduling;

namespace Zongsoft.Reporting.Tests;

public class ValueSemanticsTests
{
	[Fact]
	public void SeparatelyConstructedFieldsMatchByAllSchemaProperties()
	{
		var field = new ResultField("amount", "金额", FieldType.Decimal, false, FieldRole.Measure, 18, 2);
		var copy = new ResultField("amount", "金额", FieldType.Decimal, false, FieldRole.Measure, 18, 2);
		var columns = new HashSet<ResultField> { field };

		Assert.True(field == copy);
		Assert.True(field.Equals((object)copy));
		Assert.Contains(copy, columns);
		Assert.True(new[] { field }.SequenceEqual([copy]));

		Assert.NotEqual(field, new ResultField("Amount", "金额", FieldType.Decimal, false, FieldRole.Measure, 18, 2));
		Assert.NotEqual(field, new ResultField("amount", "合计", FieldType.Decimal, false, FieldRole.Measure, 18, 2));
		Assert.NotEqual(field, new ResultField("amount", "金额", FieldType.Int64, false, FieldRole.Measure));
		Assert.NotEqual(field, new ResultField("amount", "金额", FieldType.Decimal, true, FieldRole.Measure, 18, 2));
		Assert.NotEqual(field, new ResultField("amount", "金额", FieldType.Decimal, false, FieldRole.Detail, 18, 2));
		Assert.NotEqual(field, new ResultField("amount", "金额", FieldType.Decimal, false, FieldRole.Measure, 19, 2));
		Assert.NotEqual(field, new ResultField("amount", "金额", FieldType.Decimal, false, FieldRole.Measure, 18, 3));
	}

	[Fact]
	public void SnapshotAndLeaseRetainWorkspaceAcrossSerialization()
	{
		var workspace = Guid.NewGuid();
		var snapshot = new SnapshotManifest(workspace, Guid.NewGuid(), Guid.NewGuid(), "sales", 3, []);
		var request = new RenderRequest(workspace, snapshot.RunId, Guid.NewGuid(), snapshot.SnapshotId, "sales", 3, "pdf", 1);
		var lease = new OutputLease(Guid.NewGuid(), request, DateTimeOffset.MaxValue);

		var manifest = Assert.IsType<SnapshotManifest>(JsonSerializer.Deserialize<SnapshotManifest>(JsonSerializer.Serialize(snapshot)));
		var copy = Assert.IsType<OutputLease>(JsonSerializer.Deserialize<OutputLease>(JsonSerializer.Serialize(lease)));

		Assert.NotSame(lease.Request, copy.Request);
		Assert.True(lease == copy);
		Assert.Equal(lease.GetHashCode(), copy.GetHashCode());
		Assert.Equal(workspace, manifest.WorkspaceId);
		request.Validate(manifest, lease.Id, copy);

		var other = new SnapshotManifest(Guid.NewGuid(), snapshot.RunId, snapshot.SnapshotId, snapshot.ReportId, snapshot.Revision, snapshot.Results);
		Assert.NotEqual(snapshot, other);
		Assert.Throws<InvalidOperationException>(() => request.Validate(other, lease.Id, copy));
		Assert.DoesNotContain(lease.Id.ToString(), lease.ToString());
	}

	[Fact]
	public void QueryEqualityIncludesTheRequestBranchAndTheScriptBody()
	{
		QueryRequest first = new QueryRequest.Script("sql", "private-script");
		QueryRequest second = new QueryRequest.Script("sql", "private-script");

		Assert.True(first == second);
		Assert.Equal(first.GetHashCode(), second.GetHashCode());
		Assert.True(first != new QueryRequest.Script("sql", "different-script"));
		Assert.True(first != new QueryRequest.Command("sql"));

		var binding = new DatasetBinding.Query("orders", first, []);
		var dataset = new DatasetDefinition("actual", binding,
			new ResultSchema([new("unit", "区域", FieldType.String, false, FieldRole.Dimension)]));

		Assert.DoesNotContain("private-script", dataset.ToString());
		Assert.DoesNotContain("private-script", first.ToString());
		Assert.Contains("actual", dataset.ToString());
	}

	[Fact]
	public void SubscriptionKeysRoundTripWithoutExposingTheRecipient()
	{
		var key = new SubscriptionKey(Guid.NewGuid(), Guid.NewGuid());
		var copy = JsonSerializer.Deserialize<SubscriptionKey>(JsonSerializer.Serialize(key));

		Assert.True(key == copy);
		Assert.Equal(key.Identifier, key.ToString());

		var delivery = new SubscriptionDelivery(key.WorkspaceId, key.SubscriptionId, Guid.NewGuid(), Guid.NewGuid(), "recipient@example.org");

		Assert.DoesNotContain(delivery.Recipient, delivery.ToString());
	}
}
