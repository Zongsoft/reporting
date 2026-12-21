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

using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Runtime;

partial class SnapshotManifest
{
	#region 仓储交付
	/// <summary>运行仓储从已提交的运行记录还原的快照及其固定期限。</summary>
	public sealed class Entry
	{
		private Entry(Index storage, DateTimeOffset expiresAt)
		{
			this.Storage = storage;
			this.ExpiresAt = expiresAt;
		}

		/// <summary>获取可传递的逻辑视图。</summary>
		public SnapshotManifest Manifest => this.Storage.Manifest;
		/// <summary>获取运行记录指定的到期时间。</summary>
		public DateTimeOffset ExpiresAt { get; }
		internal Index Storage { get; }

		/// <summary>根据可信运行记录的身份核实并还原清单。调用者仍须检查提交状态、期限和访问权限。</summary>
		/// <exception cref="InvalidDataException">清单损坏、超限或与指定运行记录不符。</exception>
		public static Entry Restore(ISnapshotStore.Key key, string reportId, int publicationVersion,
			DateTimeOffset expiresAt, ReadOnlyMemory<byte> content) =>
			new(Index.Restore(key, reportId, publicationVersion, content), expiresAt);
	}
	#endregion

	/// <summary>逻辑位置映射到按首次引用顺序排列的唯一正文。片号在整个候选内分配。</summary>
	internal sealed partial class Index
	{
		#region 常量定义
		internal const int MAXIMUM_LENGTH = 1024 * 1024;
		internal const int MAXIMUM_RESULTS = 1024;
		internal const int MAXIMUM_PARTS = ISnapshotStore.MAXIMUM_PARTS;
		#endregion

		#region 私有变量
		private readonly ImmutableArray<int> _links;
		#endregion

		#region 构造函数
		internal Index(ISnapshotStore.Key key, string reportId, int publicationVersion,
			ReadOnlySpan<(string Name, int Body)> results, ImmutableArray<Body> bodies)
		{
			key.Validate();

			if(bodies.IsDefault || bodies.Length > results.Length || results.Length > MAXIMUM_RESULTS)
				throw InvalidManifest();

			// 各正文可交错分配全局片号。所有编号唯一且都小于片数即没有空洞。
			int total = 0;

			foreach(var body in bodies)
			{
				if(body == null || body.Parts.Length > MAXIMUM_PARTS - total)
					throw InvalidManifest();

				total += body.Parts.Length;
			}

			Span<bool> seen = stackalloc bool[total];
			seen.Clear();

			foreach(var body in bodies)
			{
				foreach(var part in body.Parts)
				{
					if((uint)part.Number >= (uint)total || seen[part.Number])
						throw InvalidPart(part.Number);

					seen[part.Number] = true;
				}
			}

			int next = 0;
			var links = ImmutableArray.CreateBuilder<int>(results.Length);
			var items = ImmutableArray.CreateBuilder<SnapshotResult>(results.Length);

			foreach(var (name, ordinal) in results)
			{
				if((uint)ordinal >= (uint)bodies.Length || ordinal > next)
					throw InvalidManifest();

				if(ordinal == next)
					next++;

				var body = bodies[ordinal];
				links.Add(ordinal);
				items.Add(new SnapshotResult(name, body.Schema, body.Rows));
			}

			if(next != bodies.Length)
				throw InvalidManifest();

			this.Key = key;
			this.Bodies = bodies;
			this.Manifest = new SnapshotManifest(key.WorkspaceId, key.RunId, key.SnapshotId, reportId, publicationVersion, items.MoveToImmutable());
			_links = links.MoveToImmutable();
		}
		#endregion

		#region 内部属性
		internal ISnapshotStore.Key Key { get; }
		internal SnapshotManifest Manifest { get; }
		internal ImmutableArray<Body> Bodies { get; }
		#endregion

		#region 内部方法
		internal Body Resolve(string name) => this.Resolve(this.Manifest._positions[name]);
		internal Body Resolve(int ordinal) => this.Bodies[_links[ordinal]];

		/// <summary>按计划独立核实逻辑顺序、共享关系及字段结构。</summary>
		internal void Validate(ReadOnlySpan<(string Name, int Body, ResultSchema Schema)> expected)
		{
			if(expected.Length != _links.Length)
				throw InvalidManifest();

			for(int i = 0; i < expected.Length; i++)
			{
				var result = this.Manifest.Results[i];

				if(expected[i].Name != result.Name || expected[i].Body != _links[i] || expected[i].Schema != result.Schema)
					throw InvalidManifest();
			}
		}
		#endregion

		#region 私有方法
		private static InvalidDataException InvalidManifest(Exception? error = null) =>
			new(Properties.Resources.Snapshot_InvalidManifest_Message, error);

		private static InvalidDataException InvalidPart(int number) =>
			new(string.Format(Properties.Resources.Snapshot_InvalidPart_Message, number));
		#endregion

		#region 嵌套类型
		internal sealed class Body
		{
			internal Body(SnapshotCodec codec, long rows, ImmutableArray<Part> parts)
			{
				ArgumentNullException.ThrowIfNull(codec);

				if(parts.IsDefault || parts.Length > MAXIMUM_PARTS)
					throw InvalidManifest();

				long count = 0;
				int previous = -1;
				int bitmap = (codec.Schema.Fields.Length + 7) / 8;

				foreach(var part in parts)
				{
					if(part.Number <= previous || part.RawLength < SnapshotCodec.HEADER_SIZE + part.Rows * bitmap)
						throw InvalidPart(part.Number);

					previous = part.Number;
					count = checked(count + part.Rows);

					// 原片与读入区复用，压缩片需同时容纳原文和存储字节。末尾再留一字节探测文件边界。
					int size = part.RawLength + (part.Compression == null ? 0 : part.Length) + 1;
					this.BufferSize = Math.Max(this.BufferSize, size);
					this.MaximumRows = Math.Max(this.MaximumRows, part.Rows);
				}

				if(rows != count)
					throw InvalidManifest();

				this.Codec = codec;
				this.Rows = rows;
				this.Parts = parts;
			}

			internal SnapshotCodec Codec { get; }
			internal ResultSchema Schema => this.Codec.Schema;
			internal long Rows { get; }
			internal ImmutableArray<Part> Parts { get; }
			internal int BufferSize { get; }
			internal int MaximumRows { get; }
		}

		internal readonly struct Part
		{
			internal Part(int number, int rows, int length, int rawLength, string? compression, Checksum digest)
			{
				if(number is < 0 or >= MAXIMUM_PARTS || rows is < 1 or > SnapshotCodec.MAXIMUM_ROWS ||
					length <= 0 || rawLength is <= SnapshotCodec.HEADER_SIZE or > SnapshotCodec.MAXIMUM_LENGTH ||
					(compression == null ? length != rawLength : compression != "br" || length >= rawLength) ||
					digest.Name != "SHA256" || digest.Value.Length != 32)
					throw InvalidPart(number);

				this.Number = number;
				this.Rows = rows;
				this.Length = length;
				this.RawLength = rawLength;
				this.Compression = compression;
				this.Digest = digest;
			}

			internal int Number { get; }
			internal int Rows { get; }
			internal int Length { get; }
			internal int RawLength { get; }
			internal string? Compression { get; }
			internal Checksum Digest { get; }
		}
		#endregion
	}
}
