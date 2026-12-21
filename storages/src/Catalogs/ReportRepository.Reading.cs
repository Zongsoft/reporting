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

using Zongsoft.Data;
using Zongsoft.Common;
using Zongsoft.Reporting.Catalogs;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Storages.Catalogs;

partial class ReportRepository : IReportRepository.IPublicationVerifier
{
	#region 仓储读取
	/// <inheritdoc/>
	public override ValueTask<IReportRepository.IDraft?> GetDraftAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		ValidateIdentity(workspaceId, reportId);
		CheckScope(cancellation);
		return this.GetDraftCoreAsync(workspaceId, reportId, cancellation);
	}

	/// <inheritdoc/>
	public override async ValueTask<IReportRepository.IPublication?> GetPublicationAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		ValidateIdentity(workspaceId, reportId);
		CheckScope(cancellation);
		var parts = new ManifestParts();
		Parameter[] parameters = [new("WorkspaceId", workspaceId.ToString("N")), new("ReportId", reportId)];

		// 同一条语句取得发布头、全部依赖与全部使用关系，读取器释放后才还原清单。
		await foreach(var row in _accessor.ExecuteAsync<ManifestRow>("Reporting.Catalog.GetManifest", parameters, Options, cancellation))
		{
			cancellation.ThrowIfCancellationRequested();
			parts.Add(row);
		}

		cancellation.ThrowIfCancellationRequested();
		var result = parts.Restore(this, workspaceId, reportId);
		cancellation.ThrowIfCancellationRequested();
		return result;
	}

	/// <inheritdoc/>
	public override ValueTask<Receipt?> FindAsync(Request request, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		CheckScope(cancellation);
		return this.FindCoreAsync(request, cancellation);
	}

	async ValueTask<bool> IReportRepository.IPublicationVerifier.IsCurrentAsync(ReportManifest manifest, string format, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(manifest);
		ArgumentException.ThrowIfNullOrWhiteSpace(format);
		CheckScope(cancellation);
		var row = await _accessor.SelectAsync<ManifestRow>("Reporting.ReportPublication", Key(manifest.WorkspaceId, manifest.ReportId),
			"PublicationVersion,EngineVersion,Format,DefinitionDigest,DependencyDigest", cancellation).SingleOrDefaultAsync(cancellation);

		cancellation.ThrowIfCancellationRequested();
		if(row == null || row.PublicationVersion > manifest.PublicationVersion)
			return false;

		if(row.PublicationVersion != manifest.PublicationVersion || row.Format != format || row.EngineVersion != manifest.EngineVersion ||
			!manifest.DefinitionDigest.Value.Span.SequenceEqual(row.DefinitionDigest) || !manifest.DependencyDigest.Value.Span.SequenceEqual(row.DependencyDigest))
			throw InvalidContent();

		return true;
	}
	#endregion

	#region 事务内外共用的条件查询
	private async ValueTask<IReportRepository.IDraft?> GetDraftCoreAsync(Guid workspaceId, string reportId, CancellationToken cancellation)
	{
		var row = await _accessor.SelectAsync<DraftRow>("Reporting.Report", Key(workspaceId, reportId),
			"DraftVersion,DraftDigest,DraftFormat,Publication{PublicationVersion}", cancellation).SingleOrDefaultAsync(cancellation);

		cancellation.ThrowIfCancellationRequested();
		if(row == null)
			return null;

		if(row.DraftVersion <= 0 || row.DraftDigest is not { Length: 32 } || row.DraftFormat is not ("rptj" or "rptx") ||
			row.Publication != null && row.Publication.PublicationVersion is null or <= 0)
			throw InvalidContent();

		var state = new State(workspaceId, reportId, row.DraftVersion, new Checksum("SHA256", row.DraftDigest), row.Publication?.PublicationVersion ?? 0);
		return new DraftDescriptor(this, state, row.DraftFormat);
	}

	private async ValueTask<Receipt?> FindCoreAsync(Request request, CancellationToken cancellation)
	{
		var expected = request.Expected;
		var key = Key(expected.WorkspaceId, expected.ReportId) &
			Condition.Equal("ActorId", _actorId) & Condition.Equal("OperationId", request.OperationId.ToString("N"));
		var row = await _accessor.SelectAsync<ReceiptRow>("Reporting.ReportReceipt", key,
			"DraftVersion,DraftDigest,ExpectedPublicationVersion,ExpectedDependencyDigest,PublicationVersion,DependencyDigest,PublishedTime",
			cancellation).SingleOrDefaultAsync(cancellation);

		cancellation.ThrowIfCancellationRequested();
		if(row == null)
			return null;

		if(row.DraftVersion <= 0 || row.DraftDigest is not { Length: 32 } || row.ExpectedPublicationVersion is null or < 0 ||
			row.ExpectedDependencyDigest is { Length: not 32 } || row.DependencyDigest is not { Length: 32 } ||
			row.PublishedTime <= 0 || row.PublishedTime > DateTimeOffset.MaxValue.UtcTicks)
			throw new InvalidDataException(Properties.Resources.Catalog_InvalidReceipt_Message);

		// 用回执行保存的原始条件重建意图。当前草稿和发布稿均可能已被覆盖。
		var state = new State(expected.WorkspaceId, expected.ReportId, row.DraftVersion, new Checksum("SHA256", row.DraftDigest), row.ExpectedPublicationVersion.Value);
		var original = new Request(state, request.OperationId, row.ExpectedDependencyDigest == null ? null : new Checksum("SHA256", row.ExpectedDependencyDigest));
		var receipt = Receipt.Restore(original, row.PublicationVersion, new Checksum("SHA256", row.DependencyDigest), new DateTimeOffset(row.PublishedTime, TimeSpan.Zero));
		return receipt.Matches(request) ? receipt : throw Conflict("ReportOperationConflict");
	}

	private static ConditionCollection Key(Guid workspaceId, string reportId) =>
		Condition.Equal("WorkspaceId", workspaceId.ToString("N")) & Condition.Equal("ReportId", reportId);
	#endregion

	#region 条件打开
	private async ValueTask<Stream> OpenAsync(State state, string format, CancellationToken cancellation)
	{
		CheckScope(cancellation);
		var criteria = Key(state.WorkspaceId, state.ReportId) & Condition.Equal("DraftVersion", state.DraftVersion) &
			Condition.Equal("DraftFormat", format) & Condition.Equal("DraftDigest", state.DraftDigest.Value.ToArray());
		var row = await _accessor.SelectAsync<Body>("Reporting.Report", criteria, "DraftContent", cancellation).SingleOrDefaultAsync(cancellation);
		return Verified(row?.DraftContent, state.DraftDigest, "ReportDraftChanged", cancellation);
	}

	private async ValueTask<Stream> OpenAsync(ReportManifest manifest, string format, CancellationToken cancellation)
	{
		CheckScope(cancellation);
		var criteria = Key(manifest.WorkspaceId, manifest.ReportId) & Condition.Equal("PublicationVersion", manifest.PublicationVersion) &
			Condition.Equal("EngineVersion", manifest.EngineVersion) & Condition.Equal("Format", format) &
			Condition.Equal("DefinitionDigest", manifest.DefinitionDigest.Value.ToArray()) & Condition.Equal("DependencyDigest", manifest.DependencyDigest.Value.ToArray());
		var row = await _accessor.SelectAsync<Body>("Reporting.ReportPublication", criteria, "Content", cancellation).SingleOrDefaultAsync(cancellation);
		return Verified(row?.Content, manifest.DefinitionDigest, "ReportPublicationChanged", cancellation);
	}

	private static Stream Verified(byte[]? content, Checksum digest, string conflict, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		if(content == null)
			throw Conflict(conflict);
		if(content.Length is 0 or > 1024 * 1024 || !digest.Verify(content))
			throw InvalidContent();

		cancellation.ThrowIfCancellationRequested();
		return new MemoryStream(content, false);
	}

	private static InvalidDataException InvalidContent() => new(Properties.Resources.Catalog_InvalidContent_Message);
	#endregion

	#region 嵌套类型
	private sealed class DraftDescriptor(ReportRepository repository, State state, string format) :
		ReportDescriptorBase(state.ReportId, state.ReportId, format), IReportRepository.IDraft
	{
		public State State { get; } = state;
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default) =>
			repository.OpenAsync(this.State, this.Type, cancellation);
	}

	private sealed class PublicationDescriptor(ReportRepository repository, ReportManifest manifest, string format) :
		ReportDescriptorBase(manifest.ReportId, manifest.ReportId, format), IReportRepository.IPublication
	{
		public ReportManifest Manifest { get; } = manifest;
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default) =>
			repository.OpenAsync(this.Manifest, this.Type, cancellation);
	}

	private sealed class DraftRow
	{
		public long DraftVersion { get; set; }
		public byte[]? DraftDigest { get; set; }
		public string? DraftFormat { get; set; }
		public ManifestRow? Publication { get; set; }
	}

	private sealed class ReceiptRow
	{
		public long DraftVersion { get; set; }
		public byte[]? DraftDigest { get; set; }
		public int? ExpectedPublicationVersion { get; set; }
		public byte[]? ExpectedDependencyDigest { get; set; }
		public int PublicationVersion { get; set; }
		public byte[]? DependencyDigest { get; set; }
		public long PublishedTime { get; set; }
	}

	private sealed class Body
	{
		public byte[]? DraftContent { get; set; }
		public byte[]? Content { get; set; }
	}
	#endregion
}
