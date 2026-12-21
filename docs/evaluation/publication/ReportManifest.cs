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

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Security.Cryptography;

using Zongsoft.Common;

// 第 75 稿的评审模型。沿用第 65 稿 Query 和 Function 的规范编码。
internal sealed class ReportManifest
{
	#region 构造与还原
	private ReportManifest(Guid workspaceId, string reportId, int publicationVersion, string engineVersion,
		Checksum definitionDigest, ImmutableArray<Dependency> dependencies, ImmutableArray<Use> uses)
	{
		if(workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(reportId) || publicationVersion <= 0 ||
			string.IsNullOrWhiteSpace(engineVersion) || definitionDigest.Name != "SHA256" || definitionDigest.Value.Length != 32 ||
			dependencies.IsDefault || uses.IsDefault || dependencies.Any(item => item == null) || uses.Any(item => item == null))
			throw new InvalidDataException();

		this.WorkspaceId = workspaceId;
		this.ReportId = reportId;
		this.PublicationVersion = publicationVersion;
		this.EngineVersion = engineVersion;
		this.DefinitionDigest = definitionDigest;
		this.Dependencies = dependencies;
		this.Uses = uses;
		this.DependencyDigest = Fingerprint.Dependencies(dependencies, uses);
	}

	public static ReportManifest Restore(Guid workspaceId, string reportId, int publicationVersion, string engineVersion,
		Checksum definitionDigest, Checksum dependencyDigest, ImmutableArray<Dependency> dependencies, ImmutableArray<Use> uses)
	{
		var manifest = new ReportManifest(workspaceId, reportId, publicationVersion, engineVersion, definitionDigest, dependencies, uses);

		if(manifest.DependencyDigest != dependencyDigest)
			throw new InvalidDataException();

		return manifest;
	}

	internal static ReportManifest Create(ReportPublisher.State state, ImmutableArray<Dependency> dependencies, ImmutableArray<Use> uses) =>
		new(state.WorkspaceId, state.ReportId, checked(state.PublicationVersion + 1), "E1", state.DraftDigest, dependencies, uses);
	#endregion

	#region 公共属性
	public Guid WorkspaceId { get; }
	public string ReportId { get; }
	public int PublicationVersion { get; }
	public string EngineVersion { get; }
	public Checksum DefinitionDigest { get; }
	public Checksum DependencyDigest { get; }
	public ImmutableArray<Dependency> Dependencies { get; }
	public ImmutableArray<Use> Uses { get; }
	#endregion

	#region 重写方法
	public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}@{this.PublicationVersion}";
	#endregion

	#region 嵌套类型
	public enum Kind : byte { Query = 1, Function = 2 }

	public readonly struct Key(Kind kind, string id, int? revision = null) : IEquatable<Key>
	{
		public Kind Kind { get; } = kind;
		public string Id { get; } = id;
		public int? Revision { get; } = revision;

		public bool Equals(Key other) => this.Kind == other.Kind && this.Id == other.Id && this.Revision == other.Revision;
		public override bool Equals(object? obj) => obj is Key other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.Kind, this.Id, this.Revision);
		public override string ToString() => this.Revision.HasValue ? $"{this.Kind}/{this.Id}@{this.Revision}" : $"{this.Kind}/{this.Id}";
	}

	public sealed class Dependency(Key identity, Checksum digest)
	{
		public Key Identity { get; } = identity;
		public Checksum Digest { get; } = digest;
	}

	public sealed class Use(ImmutableArray<string> path, Key target)
	{
		public ImmutableArray<string> Path { get; } = path;
		public Key Target { get; } = target;
	}
	#endregion
}

file sealed class Fingerprint : IDisposable
{
	#region 私有字段
	private static readonly UTF8Encoding _encoding = new(false, true);
	private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
	#endregion

	#region 构造函数
	private Fingerprint(string name)
	{
		this.Write(name);
		this.Write(1);
	}
	#endregion

	#region 公共方法
	public static Checksum Dependencies(IReadOnlyList<ReportManifest.Dependency> items, IReadOnlyList<ReportManifest.Use> uses)
	{
		using var writer = new Fingerprint("Zongsoft.Reporting/Dependencies");
		var known = new HashSet<ReportManifest.Key>();
		writer.Write(items.Count);

		foreach(var item in items.OrderBy(item => item.Identity.Kind).ThenBy(item => item.Identity.Id, StringComparer.Ordinal)
			.ThenBy(item => item.Identity.Revision))
		{
			if(!known.Add(item.Identity))
				throw new InvalidDataException();

			writer.Write(item.Identity);
			writer.Write(item.Digest);
		}

		var used = new HashSet<ReportManifest.Key>();
		var paths = new HashSet<(byte, string)>();
		writer.Write(uses.Count);

		foreach(var use in uses)
		{
			// 夹具拒绝含 NUL 的名称，路径连接仅用于检查重复，写摘要时仍逐段编码。
			if(!known.Contains(use.Target) || use.Path.IsDefaultOrEmpty || use.Path.Any(part => string.IsNullOrEmpty(part) || part.Contains('\0')) ||
				!paths.Add(((byte)use.Target.Kind, string.Join('\0', use.Path))))
				throw new InvalidDataException();

			used.Add(use.Target);
			writer.Write(use.Path.Length);

			foreach(var segment in use.Path)
				writer.Write(segment);

			writer.Write(use.Target);
		}

		if(used.Count != known.Count)
			throw new InvalidDataException();

		return writer.Finish();
	}

	public void Dispose() => _hash.Dispose();
	#endregion

	#region 私有方法
	private void Write(ReportManifest.Key key)
	{
		if(string.IsNullOrEmpty(key.Id) || key.Kind is not (ReportManifest.Kind.Query or ReportManifest.Kind.Function) ||
			(key.Kind == ReportManifest.Kind.Query ? key.Revision.HasValue : key.Revision is null or <= 0))
			throw new InvalidDataException();

		_hash.AppendData([(byte)key.Kind]);
		this.Write(key.Id);
		_hash.AppendData([key.Revision.HasValue ? (byte)1 : (byte)0]);

		if(key.Revision.HasValue)
			this.Write(key.Revision.Value);
	}

	private void Write(int number)
	{
		Span<byte> bytes = stackalloc byte[4];
		BinaryPrimitives.WriteUInt32BigEndian(bytes, checked((uint)number));
		_hash.AppendData(bytes);
	}

	private void Write(string text)
	{
		var bytes = _encoding.GetBytes(text);
		this.Write(bytes.Length);
		_hash.AppendData(bytes);
	}

	private void Write(Checksum digest)
	{
		if(digest.Name != "SHA256" || digest.Value.Length != 32)
			throw new InvalidDataException();

		_hash.AppendData(digest.Value.Span);
	}

	private Checksum Finish() => new("SHA256", _hash.GetHashAndReset());
	#endregion
}
