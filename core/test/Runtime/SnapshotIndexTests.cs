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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Runtime.Snapshots;

using Checksum = Zongsoft.Common.Checksum;
using Index = Zongsoft.Reporting.Runtime.SnapshotManifest.Index;

namespace Zongsoft.Reporting.Tests.Runtime;

public class SnapshotIndexTests
{
	#region 私有变量
	private readonly ISnapshotStore.Key _key = new(Guid.NewGuid(), Guid.NewGuid(), 2, Guid.NewGuid());
	private readonly DateTimeOffset _expires = DateTimeOffset.UnixEpoch.AddDays(1);
	private readonly ResultSchema _schema = new([
		new("price", "Price", FieldType.Decimal, false, FieldRole.Measure, 12, 2),
		new("title", "Title", FieldType.String, true, FieldRole.Dimension),
	]);
	#endregion

	#region 目录还原
	[Fact]
	public void RestoredBodyValidatesTheStoredBytesAndReadsIndependentBatches()
	{
		var codec = new SnapshotCodec(_schema);
		var source = new RecordBatch(_schema, [[1.20m, "first"], [9.99m, null]]);
		var data = new byte[SnapshotCodec.HEADER_SIZE + source.Rows.Sum(codec.Measure)];
		int offset = SnapshotCodec.HEADER_SIZE;

		foreach(var row in source.Rows)
		{
			int length = codec.Measure(row);
			codec.Write(row, data.AsSpan(offset, length));
			offset += length;
		}

		codec.WriteHeader(data, source.Rows.Length);
		var digest = Checksum.Compute("SHA256", data);
		var part = new Index.Part(0, source.Rows.Length, data.Length, data.Length, null, digest);
		var index = new Index(_key, "stores", 3, [("sales", 0), ("alias", 0)], [new(codec, source.Rows.Length, [part])]);
		var entry = SnapshotManifest.Entry.Restore(_key, "stores", 3, _expires, index.Encode());
		var body = entry.Storage.Resolve("alias");
		var restored = Assert.Single(body.Parts);
		Assert.True(restored.Digest.Verify(data));
		Assert.NotSame(codec, body.Codec);

		var ends = new int[body.MaximumRows];
		var token = TestContext.Current.CancellationToken;
		int count = body.Codec.Validate(data, restored.Rows, ends, 1024, 1, token);
		Assert.Equal(2, count);
		offset = SnapshotCodec.HEADER_SIZE;

		for(int i = 0; i < count; i++)
		{
			int rows = ends[i] - (i == 0 ? 0 : ends[i - 1]);
			var batch = body.Codec.Decode(data, ref offset, rows, token);
			Assert.Same(entry.Manifest.Results[0].Schema, batch.Schema);
			Assert.Equal(source.Rows[i].ToArray(), Assert.Single(batch.Rows).ToArray());
		}

		Assert.Equal(restored.RawLength, offset);
		data[^1] ^= 1;
		Assert.False(restored.Digest.Verify(data));
	}

	[Fact]
	public void PreservesSharedBodiesInterleavedPartsAndEmptyResults()
	{
		var index = this.Create();
		var bytes = index.Encode();
		var root = JsonNode.Parse(bytes.Span)!;
		Assert.Equal(1, root["version"]!.GetValue<int>());
		Assert.Equal(_key.RunId.ToString("N"), root["runId"]!.GetValue<string>());
		Assert.Null(root["expiresAt"]);
		Assert.Null(root["results"]![0]!["fields"]);
		Assert.Null(root["results"]![0]!["rows"]);
		var body = root["bodies"]![0]!;
		Assert.Equal("decimal", body["fields"]![0]!["type"]!.GetValue<string>());
		Assert.Equal("measure", body["fields"]![0]!["role"]!.GetValue<string>());
		Assert.Null(body["fields"]![1]!["precision"]);
		Assert.Null(body["parts"]![0]!["compression"]);
		Assert.Null(body["parts"]![0]!["rawLength"]);
		Assert.Equal("br", body["parts"]![1]!["compression"]!.GetValue<string>());

		var entry = SnapshotManifest.Entry.Restore(_key, "stores", 3, _expires, bytes);
		var restored = entry.Storage;
		Assert.Equal(index.Manifest, entry.Manifest);
		Assert.Equal(_expires, entry.ExpiresAt);
		Assert.Equal(_key, restored.Key);
		Assert.True(bytes.Span.SequenceEqual(restored.Encode().Span));

		var sales = restored.Resolve("sales");
		Assert.Same(sales, restored.Resolve("alias"));
		Assert.NotSame(sales, restored.Resolve("totals"));
		Assert.Same(sales.Schema, entry.Manifest.Results[1].Schema);
		Assert.Equal(3, sales.Rows);
		Assert.Equal(2, sales.MaximumRows);
		Assert.Equal(100 + 50 + 1, sales.BufferSize);
		Assert.Equal(30, restored.Resolve("totals").BufferSize);
		Assert.Equal(2, sales.Parts[1].Number);
		Assert.Equal(index.Bodies[0].Parts[1].Digest, sales.Parts[1].Digest);
		Assert.Empty(restored.Resolve("empty").Parts);
		Assert.Equal(0, restored.Resolve("empty").BufferSize);
		Assert.Equal(_schema, restored.Resolve("empty").Schema);

		restored.Validate([("sales", 0, _schema), ("alias", 0, _schema), ("totals", 1, _schema), ("empty", 2, _schema)]);
		Assert.Throws<InvalidDataException>(() => restored.Validate([("sales", 0, _schema), ("alias", 1, _schema), ("totals", 1, _schema), ("empty", 2, _schema)]));
		Assert.Throws<InvalidDataException>(() => restored.Validate([]));
	}

	[Fact]
	public void StaticReportHasNoResultsOrBodies()
	{
		var index = new Index(_key, "stores", 3, [], []);
		var entry = SnapshotManifest.Entry.Restore(_key, "stores", 3, _expires, index.Encode());

		Assert.Equal(index.Manifest, entry.Manifest);
		Assert.Empty(entry.Storage.Bodies);
		Assert.Empty(entry.Manifest.Results);
	}

	[Fact]
	public void RejectsEveryIdentityMismatch()
	{
		var bytes = this.Create().Encode();

		Reject(new(Guid.NewGuid(), _key.RunId, _key.Attempt, _key.SnapshotId));
		Reject(new(_key.WorkspaceId, Guid.NewGuid(), _key.Attempt, _key.SnapshotId));
		Reject(new(_key.WorkspaceId, _key.RunId, _key.Attempt + 1, _key.SnapshotId));
		Reject(new(_key.WorkspaceId, _key.RunId, _key.Attempt, Guid.NewGuid()));
		Reject(_key, "Stores");
		Reject(_key, version: 4);
		Assert.Throws<ArgumentException>(() => SnapshotManifest.Entry.Restore(default, "stores", 3, _expires, bytes));

		void Reject(ISnapshotStore.Key key, string report = "stores", int version = 3) =>
			Assert.Throws<InvalidDataException>(() => SnapshotManifest.Entry.Restore(key, report, version, _expires, bytes));
	}
	#endregion

	#region 格式与结构校验
	[Fact]
	public void RejectsMalformedDocumentsAndInvalidLayouts()
	{
		var source = this.Create().Encode();
		var json = Encoding.UTF8.GetString(source.Span);
		this.Reject(source[..^1]);
		this.Reject(Encoding.UTF8.GetBytes(json.Replace("\"version\":1", "\"version\":1,\"version\":1")));
		this.Reject(new byte[Index.MAXIMUM_LENGTH + 1]);
		this.Reject(ReadOnlyMemory<byte>.Empty);

		Corrupt(root => root["version"] = 2);
		Corrupt(root => root["version"] = "1");
		Corrupt(root => root["unknown"] = 1);
		Corrupt(root => root.AsObject().Remove("results"));
		Corrupt(root => root["results"]![0]!["body"] = 1);
		Corrupt(root => root["results"]![1]!["name"] = "sales");
		Corrupt(root => root["results"]![1]!["name"] = "invalid name");
		Corrupt(root => root["results"]![1]!["body"] = -1);
		Corrupt(root => root["results"]![3]!["body"] = 0);
		Corrupt(root => root["bodies"]![0]!["rows"] = 2);
		Corrupt(root => root["bodies"]![0]!["fields"]![1]!["name"] = "price");
		Corrupt(root => root["bodies"]![0]!["fields"]![0]!["type"] = "Decimal");
		Corrupt(root => root["bodies"]![0]!["fields"]![0]!["role"] = "count");
		Corrupt(root => root["bodies"]![0]!["fields"]![0]!["scale"] = 13);
		Corrupt(root => root["bodies"]![0]!["fields"]![0]!.AsObject().Remove("scale"));
		Corrupt(root => root["bodies"]![0]!["fields"]![1]!["scale"] = 0);
		Corrupt(root => root["bodies"]![0]!["fields"]![1]!["nullable"] = 0);
		Corrupt(root => root["bodies"]![0]!["fields"]!.AsArray().Clear());
		Corrupt(root => root["bodies"]![0]!["parts"]![1]!["number"] = 1);
		Corrupt(root => root["bodies"]![0]!["parts"]![1]!["number"] = 3);

		void Corrupt(Action<JsonNode> mutate)
		{
			var root = JsonNode.Parse(source.Span)!;
			mutate(root);
			this.Reject(JsonSerializer.SerializeToUtf8Bytes(root));
		}
	}

	[Fact]
	public void RejectsInconsistentPartFactsBeforeOpeningAnyStream()
	{
		var source = this.Create().Encode();
		Corrupt(0, part => part["compression"] = "br");
		Corrupt(0, part => part["rawLength"] = 29);
		Corrupt(0, part => part["length"] = 12);
		Corrupt(0, part => part["length"] = SnapshotCodec.MAXIMUM_LENGTH + 1);
		Corrupt(0, part => part["rows"] = 0);
		Corrupt(0, part => part["rows"] = 4097);
		Corrupt(0, part => part["digest"] = new string('z', 64));
		Corrupt(0, part => part["digest"] = new string('0', 63));
		Corrupt(1, part => part["compression"] = "gzip");
		Corrupt(1, part => part["compression"] = null);
		Corrupt(1, part => part["length"] = 0);
		Corrupt(1, part => part["length"] = 100);
		Corrupt(1, part => part["rawLength"] = SnapshotCodec.MAXIMUM_LENGTH + 1);
		Corrupt(1, part => part.AsObject().Remove("rawLength"));

		void Corrupt(int index, Action<JsonNode> mutate)
		{
			var root = JsonNode.Parse(source.Span)!;
			mutate(root["bodies"]![0]!["parts"]![index]!);
			var error = this.Reject(JsonSerializer.SerializeToUtf8Bytes(root));
			Assert.Equal(0, error.Data["Body"]);
			Assert.Equal(index, error.Data["Part"]);
		}
	}

	[Fact]
	public void AppliesLimitsToTheWholeIndexAndEncodedDocument()
	{
		var codec = new SnapshotCodec(_schema);
		var digest = new Checksum("SHA256", new byte[32]);
		var parts = Enumerable.Range(0, Index.MAXIMUM_PARTS).Select(i => new Index.Part(i, 1, 29, 29, null, digest)).ToImmutableArray();
		var full = new Index.Body(codec, parts.Length, parts);
		var extra = new Index.Body(codec, 1, [parts[0]]);
		var index = new Index(_key, "stores", 3, [("all", 0)], [full]);
		Assert.Equal(Index.MAXIMUM_PARTS, Index.Restore(_key, "stores", 3, index.Encode()).Resolve("all").Parts.Length);
		Assert.Throws<InvalidDataException>(() => new Index(_key, "stores", 3, [("all", 0), ("more", 1)], [full, extra]));
		Assert.Throws<InvalidDataException>(() => new Index.Body(codec, 2, [parts[1], parts[0]]));
		Assert.Throws<InvalidDataException>(() => new Index.Body(codec, 0, [default]));
		Assert.Throws<InvalidDataException>(() => new Index.Part(0, 1, 29, 29, null, default));
		Assert.Throws<InvalidDataException>(() => new Index(_key, "stores", 3, new (string, int)[Index.MAXIMUM_RESULTS + 1], []));

		var columns = Enumerable.Range(0, 64).Select(i => new ResultField($"c{i}", new string('x', 256), FieldType.Date, false, FieldRole.Detail));
		var empty = new Index.Body(new SnapshotCodec(new ResultSchema(columns)), 0, []);
		var large = new Index(_key, "stores", 3, Enumerable.Range(0, 64).Select(i => ($"r{i}", i)).ToArray(), [.. Enumerable.Repeat(empty, 64)]);
		Assert.Throws<InvalidDataException>(() => large.Encode());
	}
	#endregion

	#region 辅助方法
	private Index Create()
	{
		var codec = new SnapshotCodec(_schema);
		var digest = new Checksum("SHA256", Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());

		return new Index(_key, "stores", 3, [("sales", 0), ("alias", 0), ("totals", 1), ("empty", 2)], [
			new(codec, 3, [new(0, 1, 29, 29, null, digest), new(2, 2, 50, 100, "br", digest)]),
			new(codec, 1, [new(1, 1, 29, 29, null, digest)]),
			new(codec, 0, []),
		]);
	}

	private InvalidDataException Reject(ReadOnlyMemory<byte> bytes) =>
		Assert.Throws<InvalidDataException>(() => SnapshotManifest.Entry.Restore(_key, "stores", 3, _expires, bytes));
	#endregion
}
