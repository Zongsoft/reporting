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
using System.Threading;
using System.Threading.Tasks;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Security.Cryptography;

using Zongsoft.Common;
using Zongsoft.Data;

internal sealed partial class ReportRepository
{
	#region 清单查询
	// 仅由第 75、76 稿原实验显式选择，禁止按执行结果自动降级。
	public bool UseBaseline { get; init; }

	public async ValueTask<IReportRepository.IPublication?> GetPublicationAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		if(this.UseBaseline)
			return await this.ReadBaselineAsync(workspaceId, reportId, cancellation);

		this.Check(cancellation);
		var rows = new Parts();
		Parameter[] parameters = [new("WorkspaceId", workspaceId.ToString("N")), new("ReportId", reportId)];

		// 实验编译引用的旧 Core 尚无 Strict，命名命令仅在有此契约的运行环境中执行。
		var options = new DataExecuteOptions();
		var strict = typeof(IDataExecuteOptions).GetProperty("Strict") ?? throw new MissingMemberException();
		strict.SetValue(options, true);
		this.MetadataReads++;

		await foreach(var row in data.ExecuteAsync<ManifestRow>("Reporting.Catalog.GetManifest", parameters, options, cancellation))
		{
			cancellation.ThrowIfCancellationRequested();
			rows.Add(row);

			if(row.Part == 0 && this.OnHeader is { } inject)
				await inject();
		}

		cancellation.ThrowIfCancellationRequested();
		return rows.Restore(this, workspaceId, reportId);
	}
	#endregion

	#region 对照读取
	private const string HEADER = "PublicationVersion,EngineVersion,Format,DefinitionDigest,DependencyDigest";
	private const string ITEMS = "Kind,DependencyId,DependencyRevision,Digest";
	private const string USES = "Ordinal,Kind,DependencyId,DependencyRevision,Path,PathDigest";

	internal async ValueTask<IReportRepository.IPublication?> ReadBaselineAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		this.Check(cancellation);
		var key = Key(workspaceId, reportId);
		var header = await ReadHeaderAsync();

		if(header == null)
			return null;

		if(this.OnHeader is { } inject)
			await inject();

		this.MetadataReads++;
		var items = await data.SelectAsync<ManifestRow>("Reporting.ReportDependency", key, ITEMS, cancellation).ToArrayAsync(cancellation);
		this.MetadataReads++;
		var uses = await data.SelectAsync<ManifestRow>("Reporting.ReportDependencyUse", key, USES, cancellation).ToArrayAsync(cancellation);
		var end = await ReadHeaderAsync();

		if(end == null || header.PublicationVersion != end.PublicationVersion)
			throw new OperationException("ReportPublicationChanged", null);

		if(header.EngineVersion != end.EngineVersion || header.Format != end.Format ||
			!header.DefinitionDigest!.SequenceEqual(end.DefinitionDigest!) || !header.DependencyDigest!.SequenceEqual(end.DependencyDigest!))
			throw new InvalidDataException();

		return this.Combine(workspaceId, reportId, header, items, uses);

		async ValueTask<ManifestRow?> ReadHeaderAsync()
		{
			this.MetadataReads++;
			return await data.SelectAsync<ManifestRow>("Reporting.ReportPublication", key, HEADER, cancellation).SingleOrDefaultAsync(cancellation);
		}
	}

	internal async ValueTask<IReportRepository.IPublication?> ReadAssociationsAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		this.Check(cancellation);
		const string SCHEMA = HEADER + ",Dependencies{" + ITEMS + "},Uses{" + USES + "}";
		var row = await data.SelectAsync<PublicationRow>("Reporting.ReportPublication", Key(workspaceId, reportId), SCHEMA, cancellation)
			.SingleOrDefaultAsync(cancellation);
		return row == null ? null : this.Combine(workspaceId, reportId, row, row.Dependencies, row.Uses);
	}

	// 两次读取的对照。使用行为根，天然看不到无人引用的依赖。
	internal async ValueTask<IReportRepository.IPublication?> ReadJoinedAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		this.Check(cancellation);
		var key = Key(workspaceId, reportId);
		var header = await data.SelectAsync<ManifestRow>("Reporting.ReportPublication", key, HEADER, cancellation).SingleOrDefaultAsync(cancellation);

		if(header == null)
			return null;

		if(this.OnHeader is { } inject)
			await inject();

		var uses = await data.SelectAsync<JoinedRow>("Reporting.ReportDependencyUse", key, USES + ",Dependency{" + ITEMS + "}", cancellation)
			.ToArrayAsync(cancellation);
		var items = uses.Select(use => use.Dependency ?? throw new InvalidDataException())
			.DistinctBy(item => (item.Kind, item.DependencyId, item.DependencyRevision)).ToArray();
		return this.Combine(workspaceId, reportId, header, items, uses);
	}

	private PublicationDescriptor? Combine(Guid workspaceId, string reportId, ManifestRow header, ManifestRow[] items, ManifestRow[] uses)
	{
		var rows = new Parts();
		header.Part = 0;
		rows.Add(header);

		foreach(var item in items)
		{
			item.Part = 1;
			rows.Add(item);
		}

		foreach(var use in uses)
		{
			use.Part = 2;
			rows.Add(use);
		}

		return rows.Restore(this, workspaceId, reportId);
	}
	#endregion

	#region 路径编码
	private static readonly UTF8Encoding _encoding = new(false, true);

	internal static byte[] EncodePath(ImmutableArray<string> segments)
	{
		using var buffer = new MemoryStream();
		Span<byte> number = stackalloc byte[4];
		BinaryPrimitives.WriteInt32BigEndian(number, segments.Length);
		buffer.Write(number);

		foreach(var segment in segments)
		{
			var bytes = _encoding.GetBytes(segment);
			BinaryPrimitives.WriteInt32BigEndian(number, bytes.Length);
			buffer.Write(number);
			buffer.Write(bytes);
		}

		return buffer.ToArray();
	}

	private static ImmutableArray<string> DecodePath(ReadOnlySpan<byte> path)
	{
		var count = ReadLength(ref path);

		if(count > path.Length / 5)
			throw new InvalidDataException();

		var result = ImmutableArray.CreateBuilder<string>(count);

		for(int i = 0; i < count; i++)
		{
			var length = ReadLength(ref path);

			if(length > path.Length)
				throw new InvalidDataException();

			result.Add(_encoding.GetString(path[..length]));
			path = path[length..];
		}

		if(!path.IsEmpty)
			throw new InvalidDataException();

		return result.MoveToImmutable();

		static int ReadLength(ref ReadOnlySpan<byte> bytes)
		{
			if(bytes.Length < 4)
				throw new InvalidDataException();

			var length = BinaryPrimitives.ReadInt32BigEndian(bytes);

			if(length <= 0)
				throw new InvalidDataException();

			bytes = bytes[4..];
			return length;
		}
	}
	#endregion

	#region 嵌套类型
	public class ManifestRow
	{
		public int? Part { get; set; }
		public int? PublicationVersion { get; set; }
		public string? EngineVersion { get; set; }
		public string? Format { get; set; }
		public byte[]? DefinitionDigest { get; set; }
		public byte[]? DependencyDigest { get; set; }
		public short? Kind { get; set; }
		public string? DependencyId { get; set; }
		public int? DependencyRevision { get; set; }
		public byte[]? Digest { get; set; }
		public int? Ordinal { get; set; }
		public byte[]? Path { get; set; }
		public byte[]? PathDigest { get; set; }
	}

	public sealed class JoinedRow : ManifestRow
	{
		public ManifestRow? Dependency { get; set; }
	}

	public sealed class PublicationRow : ManifestRow
	{
		public ManifestRow[] Dependencies { get; set; } = [];
		public ManifestRow[] Uses { get; set; } = [];
	}

	private sealed class Parts
	{
		// 评审夹具的限额，仅用于验证边界，不是产品默认值。
		private int _budget = 1024 * 1024;
		private ManifestRow? _header;
		private readonly List<ReportManifest.Dependency> _dependencies = [];
		private readonly Dictionary<int, ReportManifest.Use> _uses = [];

		public void Add(ManifestRow row)
		{
			switch(row.Part)
			{
				case 0 when _header == null && row.PublicationVersion > 0 && row.Format is "rptj" or "rptx" &&
					row.EngineVersion != null && row.DefinitionDigest?.Length == 32 && row.DependencyDigest?.Length == 32:
					_header = row;
					break;
				case 1 when _dependencies.Count < 1024 && row.Digest?.Length == 32:
					_dependencies.Add(new(GetKey(row), new Checksum("SHA256", row.Digest)));
					break;
				case 2 when row.Ordinal is >= 0 and < 4096 && row.Path is { Length: > 0 and <= 16384 } && row.PathDigest?.Length == 32:
					_budget -= row.Path.Length;

					if(_budget < 0 || !SHA256.HashData(row.Path).AsSpan().SequenceEqual(row.PathDigest) ||
						!_uses.TryAdd(row.Ordinal.Value, new(DecodePath(row.Path), GetKey(row))))
						throw new InvalidDataException();

					break;
				default:
					throw new InvalidDataException();
			}
		}

		public PublicationDescriptor? Restore(ReportRepository repository, Guid workspaceId, string reportId)
		{
			if(_header == null)
				return _dependencies.Count == 0 && _uses.Count == 0 ? null : throw new InvalidDataException();

			var uses = ImmutableArray.CreateBuilder<ReportManifest.Use>(_uses.Count);

			for(int i = 0; i < _uses.Count; i++)
				uses.Add(_uses.TryGetValue(i, out var use) ? use : throw new InvalidDataException());

			var manifest = ReportManifest.Restore(workspaceId, reportId, _header.PublicationVersion!.Value, _header.EngineVersion!,
				new Checksum("SHA256", _header.DefinitionDigest!), new Checksum("SHA256", _header.DependencyDigest!),
				_dependencies.OrderBy(item => item.Identity.Kind).ThenBy(item => item.Identity.Id, StringComparer.Ordinal)
					.ThenBy(item => item.Identity.Revision).ToImmutableArray(), uses.MoveToImmutable());
			return new PublicationDescriptor(repository, manifest, _header.Format!);
		}

		private static ReportManifest.Key GetKey(ManifestRow row)
		{
			if(string.IsNullOrEmpty(row.DependencyId))
				throw new InvalidDataException();

			return (row.Kind, row.DependencyRevision) switch
			{
				(1, 0) => new(ReportManifest.Kind.Query, row.DependencyId),
				(2, > 0) => new(ReportManifest.Kind.Function, row.DependencyId, row.DependencyRevision),
				_ => throw new InvalidDataException(),
			};
		}
	}
	#endregion
}
