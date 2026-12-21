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

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Catalogs;

/// <summary>为嵌入应用保存当前草稿、当前发布稿与本进程内的成功回执。宿主负责核实访问权限。</summary>
public sealed partial class MemoryReportRepository : ReportRepositoryBase, IReportRepository.IPublicationVerifier
{
	#region 私有变量
	private readonly Storage _storage;
	private readonly string? _actorId;
	#endregion

	#region 构造函数
	/// <summary>创建独立的内存目录，默认使用单一嵌入主体。</summary>
	/// <param name="maxReceipts">整个目录保留的成功回执数上限。达到上限时拒绝新发布，既有回执仍可核实。</param>
	public MemoryReportRepository(int maxReceipts = int.MaxValue)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReceipts);
		_storage = new Storage(maxReceipts);
	}

	private MemoryReportRepository(Storage storage, string actorId)
	{
		_storage = storage;
		_actorId = actorId;
	}
	#endregion

	#region 作用域
	/// <inheritdoc/>
	public override IReportRepository.Capabilities Features => IReportRepository.Capabilities.None;

	/// <summary>绑定受信宿主已核实的操作者。共享同一个目录，按操作者隔离操作号与回执。</summary>
	/// <param name="actorId">区分大小写的操作者标识。</param>
	/// <returns>用于本次操作的仓储。绑定身份本身不授予目录读写权。</returns>
	public MemoryReportRepository ForActor(string actorId)
	{
		ValidateActor(actorId);
		return new(_storage, actorId);
	}
	#endregion

	#region 草稿操作
	/// <inheritdoc/>
	public override ValueTask<IReportRepository.IDraft?> GetDraftAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		ValidateIdentity(workspaceId, reportId);
		var entry = this.Get(workspaceId, reportId, cancellation);
		return ValueTask.FromResult<IReportRepository.IDraft?>(entry == null ? null : new DraftDescriptor(this, entry.State, entry.Draft.Format));
	}

	/// <inheritdoc/>
	protected override ValueTask<State> OnSaveAsync(Guid workspaceId, string reportId, long expectedDraftVersion, Document draft, CancellationToken cancellation)
	{
		lock(_storage.SyncRoot)
		{
			cancellation.ThrowIfCancellationRequested();
			var current = _storage.Reports.GetValueOrDefault((workspaceId, reportId));
			CheckVersion(current, expectedDraftVersion);
			var state = new State(workspaceId, reportId, checked(expectedDraftVersion + 1), draft.Digest, current?.State.PublicationVersion ?? 0);
			_storage.Reports[(workspaceId, reportId)] = new Entry(state, draft, current?.Publication);
			return ValueTask.FromResult(state);
		}

		static void CheckVersion(Entry? entry, long expected)
		{
			if((entry?.State.DraftVersion ?? 0) != expected)
				throw Conflict("ReportDraftChanged");
		}
	}
	#endregion

	#region 发布操作
	/// <inheritdoc/>
	public override ValueTask<IReportRepository.IPublication?> GetPublicationAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		ValidateIdentity(workspaceId, reportId);
		var publication = this.Get(workspaceId, reportId, cancellation)?.Publication;
		return ValueTask.FromResult<IReportRepository.IPublication?>(publication == null ? null :
			new PublicationDescriptor(this, publication.Manifest, publication.Document.Format));
	}

	/// <inheritdoc/>
	public override ValueTask<Receipt?> FindAsync(Request request, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		lock(_storage.SyncRoot)
		{
			cancellation.ThrowIfCancellationRequested();
			return ValueTask.FromResult(this.Find(request));
		}
	}

	/// <inheritdoc/>
	protected override ValueTask<Receipt> OnCommitAsync(Change change, CancellationToken cancellation)
	{
		var request = change.Request;
		var expected = request.Expected;
		var manifest = change.Manifest;
		var key = (expected.WorkspaceId, expected.ReportId);

		lock(_storage.SyncRoot)
		{
			cancellation.ThrowIfCancellationRequested();

			// 同一次操作可能已成功且随后又有新稿。先查原始意图，再判断当前版本。
			if(this.Find(request) is { } existing)
				return ValueTask.FromResult(existing);

			if(!_storage.Reports.TryGetValue(key, out var current))
				throw Conflict("ReportDraftChanged");

			ValidatePublication(current.State, change);

			if(_storage.Receipts.Count >= _storage.MaxReceipts)
				throw Conflict("ReportReceiptLimit");

			var state = new State(expected.WorkspaceId, expected.ReportId, expected.DraftVersion, current.Draft.Digest, manifest.PublicationVersion);
			var next = new Entry(state, current.Draft, new Publication(manifest, current.Draft));
			var receipt = Receipt.Restore(request, manifest.PublicationVersion, manifest.DependencyDigest, DateTimeOffset.UtcNow);

			// 先完成所有可能失败的构造。锁内登记回执后只替换已存在的目录项，不再检查取消。
			cancellation.ThrowIfCancellationRequested();
			_storage.Receipts.Add(this.GetOperation(request), receipt);
			_storage.Reports[key] = next;
			return ValueTask.FromResult(receipt);
		}
	}

	ValueTask<bool> IReportRepository.IPublicationVerifier.IsCurrentAsync(ReportManifest manifest, string format, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(manifest);
		ArgumentException.ThrowIfNullOrWhiteSpace(format);
		return ValueTask.FromResult(this.GetCurrent(manifest, format, cancellation) != null);
	}
	#endregion

	#region 私有方法
	private Entry? Get(Guid workspaceId, string reportId, CancellationToken cancellation)
	{
		lock(_storage.SyncRoot)
		{
			cancellation.ThrowIfCancellationRequested();
			return _storage.Reports.GetValueOrDefault((workspaceId, reportId));
		}
	}

	private Publication? GetCurrent(ReportManifest manifest, string format, CancellationToken cancellation)
	{
		var publication = this.Get(manifest.WorkspaceId, manifest.ReportId, cancellation)?.Publication;

		if(publication == null || publication.Manifest.PublicationVersion > manifest.PublicationVersion)
			return null;

		var current = publication.Manifest;

		if(current.PublicationVersion != manifest.PublicationVersion || current.EngineVersion != manifest.EngineVersion ||
			current.DefinitionDigest != manifest.DefinitionDigest || current.DependencyDigest != manifest.DependencyDigest ||
			publication.Document.Format != format)
			throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);

		return publication;
	}

	private (Guid, string, string?, Guid) GetOperation(Request request) =>
		(request.Expected.WorkspaceId, request.Expected.ReportId, _actorId, request.OperationId);

	private Receipt? Find(Request request)
	{
		if(!_storage.Receipts.TryGetValue(this.GetOperation(request), out var receipt))
			return null;

		return receipt.Matches(request) ? receipt : throw Conflict("ReportOperationConflict");
	}
	#endregion

	#region 嵌套类型
	private sealed class Storage(int maxReceipts)
	{
		internal Lock SyncRoot { get; } = new();
		internal int MaxReceipts { get; } = maxReceipts;
		internal Dictionary<(Guid Workspace, string Report), Entry> Reports { get; } = [];
		internal Dictionary<(Guid Workspace, string Report, string? Actor, Guid Operation), Receipt> Receipts { get; } = [];
	}

	private sealed class Entry(State state, Document draft, Publication? publication)
	{
		internal State State { get; } = state;
		internal Document Draft { get; } = draft;
		internal Publication? Publication { get; } = publication;
	}

	private sealed class Publication(ReportManifest manifest, Document document)
	{
		internal ReportManifest Manifest { get; } = manifest;
		internal Document Document { get; } = document;
	}
	#endregion
}
