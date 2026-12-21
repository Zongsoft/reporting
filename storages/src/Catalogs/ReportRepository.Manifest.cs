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
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;

using Zongsoft.Common;
using Zongsoft.Reporting.Catalogs;

namespace Zongsoft.Reporting.Storages.Catalogs;

partial class ReportRepository
{
	#region 路径编码
	private const int MAXIMUM_PATH_BYTES = 16 * 1024;
	private static readonly UTF8Encoding _encoding = new(false, true);

	// 明确保存段数和逐段字节数，段内的斜杠或其他分隔字符不影响还原。
	private static byte[] EncodePath(ImmutableArray<string> path)
	{
		int size = sizeof(int);

		foreach(var segment in path)
			size = checked(size + sizeof(int) + _encoding.GetByteCount(segment));

		if(size > MAXIMUM_PATH_BYTES)
			throw InvalidContent();

		var buffer = new byte[size];
		BinaryPrimitives.WriteInt32BigEndian(buffer, path.Length);
		int offset = sizeof(int);

		foreach(var segment in path)
		{
			int length = _encoding.GetBytes(segment, buffer.AsSpan(offset + sizeof(int)));
			BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset), length);
			offset += sizeof(int) + length;
		}

		return buffer;
	}

	private static ImmutableArray<string> DecodePath(ReadOnlySpan<byte> path)
	{
		int count = ReadLength(ref path);
		if(count > 64 || count > path.Length / (sizeof(int) + 1))
			throw InvalidContent();

		var result = ImmutableArray.CreateBuilder<string>(count);
		for(int i = 0; i < count; i++)
		{
			int length = ReadLength(ref path);

			if(length > path.Length)
				throw InvalidContent();

			result.Add(_encoding.GetString(path[..length]));
			path = path[length..];
		}

		return path.IsEmpty ? result.MoveToImmutable() : throw InvalidContent();

		static int ReadLength(ref ReadOnlySpan<byte> bytes)
		{
			if(!BinaryPrimitives.TryReadInt32BigEndian(bytes, out int length) || length <= 0)
				throw InvalidContent();

			bytes = bytes[sizeof(int)..];
			return length;
		}
	}
	#endregion

	#region 行投影
	private sealed class ManifestRow
	{
		#region 公共属性
		public int? Part { get; set; }
		public int? PublicationVersion { get; set; }
		public string? EngineVersion { get; set; }
		public string? Format { get; set; }
		public byte[]? DefinitionDigest { get; set; }
		public byte[]? DependencyDigest { get; set; }
		public int? Kind { get; set; }
		public string? DependencyId { get; set; }
		public int? DependencyRevision { get; set; }
		public byte[]? Digest { get; set; }
		public int? Ordinal { get; set; }
		public byte[]? Path { get; set; }
		public byte[]? PathDigest { get; set; }
		#endregion

		internal ReportManifest.Key GetKey()
		{
			if(string.IsNullOrEmpty(this.DependencyId))
				throw InvalidContent();

			return (this.Kind, this.DependencyRevision) switch
			{
				(1, 0) => new(ReportManifest.Kind.Query, this.DependencyId),
				(2, > 0) => new(ReportManifest.Kind.Function, this.DependencyId, this.DependencyRevision),
				(3, > 0) => new(ReportManifest.Kind.Resource, this.DependencyId, this.DependencyRevision),
				_ => throw InvalidContent(),
			};
		}
	}
	#endregion

	#region 清单还原
	// 不依赖 UNION ALL 分支的到达次序。领用时再按序号核对使用关系的连续性。
	private sealed class ManifestParts
	{
		private int _remaining = 1024 * 1024;
		private ManifestRow? _header;
		private readonly List<ReportManifest.Dependency> _dependencies = [];
		private readonly Dictionary<int, ReportManifest.Use> _uses = [];

		internal void Add(ManifestRow row)
		{
			try
			{
				switch(row.Part)
				{
					case 0 when _header == null && row.PublicationVersion > 0 && row.Format is "rptj" or "rptx" &&
						row.EngineVersion != null && row.DefinitionDigest?.Length == 32 && row.DependencyDigest?.Length == 32:
						_header = row;
						break;
					case 1 when _dependencies.Count < 3 * 1024 && row.Digest?.Length == 32:
						_dependencies.Add(new(row.GetKey(), new Checksum("SHA256", row.Digest)));
						break;
					case 2 when row.Ordinal is >= 0 and < 4096 && row.Path is { Length: > 0 and <= MAXIMUM_PATH_BYTES } && row.PathDigest?.Length == 32:
						_remaining -= row.Path.Length;
						if(_remaining < 0 || !SHA256.HashData(row.Path).AsSpan().SequenceEqual(row.PathDigest) ||
							!_uses.TryAdd(row.Ordinal.Value, new(DecodePath(row.Path), row.GetKey())))
							throw InvalidContent();

						break;
					default:
						throw InvalidContent();
				}
			}
			catch(ArgumentException error)
			{
				throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message, error);
			}
		}

		internal PublicationDescriptor? Restore(ReportRepository repository, Guid workspaceId, string reportId)
		{
			if(_header == null)
				return _dependencies.Count == 0 && _uses.Count == 0 ? null : throw InvalidContent();

			var uses = ImmutableArray.CreateBuilder<ReportManifest.Use>(_uses.Count);

			for(int i = 0; i < _uses.Count; i++)
				uses.Add(_uses.TryGetValue(i, out var use) ? use : throw InvalidContent());

			var manifest = ReportManifest.Restore(workspaceId, reportId, _header.PublicationVersion!.Value, _header.EngineVersion!,
				new Checksum("SHA256", _header.DefinitionDigest!), new Checksum("SHA256", _header.DependencyDigest!),
				[.. _dependencies], uses.MoveToImmutable());
			return new PublicationDescriptor(repository, manifest, _header.Format!);
		}
	}
	#endregion
}
