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

using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Runtime;

partial class SnapshotManifest
{
	partial class Index
	{
		#region 常量定义
		private const int VERSION = 1;
		#endregion

		#region 静态变量
		private static readonly UTF8Encoding _utf8 = new(false, true);
		#endregion

		#region 清单还原
		internal static Index Restore(ISnapshotStore.Key key, string reportId, int publicationVersion, ReadOnlyMemory<byte> content)
		{
			key.Validate();

			if(content.Length is 0 or > MAXIMUM_LENGTH)
				throw InvalidManifest();

			int result = -1, body = -1, field = -1, part = -1;

			try
			{
				using var document = JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = 10, AllowDuplicateProperties = false });
				var root = document.RootElement;

				// 拒绝重复成员后，核实成员总数并逐项取得全部必填成员，禁止未知成员替代缺项。
				if(root.GetPropertyCount() != 9 || root.GetProperty("version").GetInt32() != VERSION ||
					!root.GetProperty("workspaceId").ValueEquals(key.WorkspaceId.ToString("N")) ||
					!root.GetProperty("runId").ValueEquals(key.RunId.ToString("N")) ||
					root.GetProperty("attempt").GetInt32() != key.Attempt ||
					!root.GetProperty("snapshotId").ValueEquals(key.SnapshotId.ToString("N")) ||
					!root.GetProperty("reportId").ValueEquals(reportId) ||
					root.GetProperty("publicationVersion").GetInt32() != publicationVersion)
					throw InvalidManifest();

				var results = root.GetProperty("results");
				var bodies = root.GetProperty("bodies");

				if(results.GetArrayLength() > MAXIMUM_RESULTS || bodies.GetArrayLength() > results.GetArrayLength())
					throw InvalidManifest();

				var links = new (string Name, int Body)[results.GetArrayLength()];

				foreach(var item in results.EnumerateArray())
				{
					result++;

					if(item.GetPropertyCount() != 2)
						throw InvalidManifest();

					links[result] = (item.GetProperty("name").GetString()!, item.GetProperty("body").GetInt32());
				}

				result = -1;
				var entries = ImmutableArray.CreateBuilder<Body>(bodies.GetArrayLength());
				int remaining = MAXIMUM_PARTS;

				foreach(var item in bodies.EnumerateArray())
				{
					body++;

					if(item.GetPropertyCount() != 3)
						throw InvalidManifest();

					var fields = item.GetProperty("fields");
					var parts = item.GetProperty("parts");

					if(fields.GetArrayLength() is < 1 or > SnapshotCodec.MAXIMUM_COLUMNS || parts.GetArrayLength() > remaining)
						throw InvalidManifest();

					var columns = ImmutableArray.CreateBuilder<ResultField>(fields.GetArrayLength());

					foreach(var column in fields.EnumerateArray())
					{
						field++;
						columns.Add(ReadField(column));
					}

					field = -1;
					var codec = new SnapshotCodec(new ResultSchema(columns.MoveToImmutable()));
					var fragments = ImmutableArray.CreateBuilder<Part>(parts.GetArrayLength());

					foreach(var fragment in parts.EnumerateArray())
					{
						part++;
						fragments.Add(ReadPart(fragment));
					}

					part = -1;
					remaining -= fragments.Count;
					entries.Add(new Body(codec, item.GetProperty("rows").GetInt64(), fragments.MoveToImmutable()));
				}

				body = -1;
				return new Index(key, reportId, publicationVersion, links, entries.MoveToImmutable());
			}
			catch(Exception error) when(error is JsonException or FormatException or KeyNotFoundException or InvalidOperationException or ArgumentException or OverflowException or InvalidDataException)
			{
				var failure = InvalidManifest(error);

				if(result >= 0)
					failure.Data["Result"] = result;
				if(body >= 0)
					failure.Data["Body"] = body;
				if(field >= 0)
					failure.Data["Field"] = field;
				if(part >= 0)
					failure.Data["Part"] = part;

				throw failure;
			}
		}

		private static ResultField ReadField(JsonElement field)
		{
			var type = (FieldType)ReadTerm(field.GetProperty("type"), DefinitionScalar.Kind.FieldType);
			var role = (FieldRole)ReadTerm(field.GetProperty("role"), DefinitionScalar.Kind.FieldRole);

			if(field.GetPropertyCount() != (type == FieldType.Decimal ? 7 : 5))
				throw InvalidManifest();

			return new ResultField(field.GetProperty("name").GetString()!, field.GetProperty("label").GetString()!,
				type, field.GetProperty("nullable").GetBoolean(), role,
				type == FieldType.Decimal ? field.GetProperty("precision").GetByte() : null,
				type == FieldType.Decimal ? field.GetProperty("scale").GetByte() : null);
		}

		private static Part ReadPart(JsonElement part)
		{
			bool packed = part.TryGetProperty("compression", out var compression);
			int number = part.GetProperty("number").GetInt32();
			int length = part.GetProperty("length").GetInt32();
			var digest = part.GetProperty("digest").GetString();

			if(part.GetPropertyCount() != (packed ? 6 : 4) || packed && !compression.ValueEquals("br"u8) || digest?.Length != 64)
				throw InvalidPart(number);

			return new Part(number, part.GetProperty("rows").GetInt32(), length,
				packed ? part.GetProperty("rawLength").GetInt32() : length, packed ? "br" : null,
				new Common.Checksum("SHA256", Convert.FromHexString(digest)));
		}

		private static int ReadTerm(JsonElement element, DefinitionScalar.Kind kind) =>
			element.GetString() is { } text && DefinitionScalar.TryParse(kind, text, out var value, out _) ? value.Number : throw InvalidManifest();
		#endregion

		#region 清单编码
		/// <summary>只持久化结果到正文的映射。期限来自运行记录，结构和行数只在正文中写一次。</summary>
		internal ReadOnlyMemory<byte> Encode()
		{
			var buffer = new ArrayBufferWriter<byte>();
			using var writer = new Utf8JsonWriter(buffer);

			writer.WriteStartObject();
			writer.WriteNumber("version", VERSION);
			writer.WriteString("workspaceId", this.Key.WorkspaceId.ToString("N"));
			writer.WriteString("runId", this.Key.RunId.ToString("N"));
			writer.WriteNumber("attempt", this.Key.Attempt);
			writer.WriteString("snapshotId", this.Key.SnapshotId.ToString("N"));
			WriteText(writer, "reportId", this.Manifest.ReportId);
			writer.WriteNumber("publicationVersion", this.Manifest.Revision);

			writer.WriteStartArray("results");

			for(int i = 0; i < _links.Length; i++)
			{
				writer.WriteStartObject();
				writer.WriteString("name", this.Manifest.Results[i].Name);
				writer.WriteNumber("body", _links[i]);
				writer.WriteEndObject();
				CheckSize(writer);
			}

			writer.WriteEndArray();
			writer.WriteStartArray("bodies");

			foreach(var body in this.Bodies)
			{
				writer.WriteStartObject();
				writer.WriteStartArray("fields");

				foreach(var field in body.Schema.Fields)
				{
					WriteField(writer, field);
					CheckSize(writer);
				}

				writer.WriteEndArray();
				writer.WriteNumber("rows", body.Rows);
				writer.WriteStartArray("parts");

				foreach(var part in body.Parts)
				{
					WritePart(writer, part);
					CheckSize(writer);
				}

				writer.WriteEndArray();
				writer.WriteEndObject();
			}

			writer.WriteEndArray();
			writer.WriteEndObject();
			CheckSize(writer);
			writer.Flush();
			return buffer.WrittenMemory;
		}

		private static void WriteField(Utf8JsonWriter writer, ResultField field)
		{
			writer.WriteStartObject();
			writer.WriteString("name", field.Name);
			WriteText(writer, "label", field.Label);
			writer.WriteString("type", GetTerm(DefinitionScalar.Kind.FieldType, (int)field.Type));
			writer.WriteString("role", GetTerm(DefinitionScalar.Kind.FieldRole, (int)field.Role));
			writer.WriteBoolean("nullable", field.Nullable);

			if(field.Type == FieldType.Decimal)
			{
				writer.WriteNumber("precision", field.Precision!.Value);
				writer.WriteNumber("scale", field.Scale!.Value);
			}

			writer.WriteEndObject();
		}

		private static void WritePart(Utf8JsonWriter writer, Part part)
		{
			writer.WriteStartObject();
			writer.WriteNumber("number", part.Number);
			writer.WriteNumber("rows", part.Rows);
			writer.WriteNumber("length", part.Length);
			writer.WriteString("digest", Convert.ToHexString(part.Digest.Value.Span));

			if(part.Compression != null)
			{
				writer.WriteString("compression", part.Compression);
				writer.WriteNumber("rawLength", part.RawLength);
			}

			writer.WriteEndObject();
		}

		private static void CheckSize(Utf8JsonWriter writer)
		{
			if(writer.BytesCommitted + writer.BytesPending > MAXIMUM_LENGTH)
				throw InvalidManifest();
		}

		private static void WriteText(Utf8JsonWriter writer, string name, string value)
		{
			// 防止 JSON 写入器以替代字符静默改写无效的 UTF-16。
			if(value.Length > MAXIMUM_LENGTH || _utf8.GetByteCount(value) > MAXIMUM_LENGTH)
				throw InvalidManifest();

			writer.WriteString(name, value);
		}

		private static string GetTerm(DefinitionScalar.Kind kind, int number) =>
			DefinitionScalar.TryFormat(kind, new DefinitionScalar.Value(number), out var text, out _) ? text : throw InvalidManifest();
		#endregion
	}
}
