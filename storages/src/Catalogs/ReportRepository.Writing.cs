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

using System.Security.Cryptography;

using Zongsoft.Data;
using Zongsoft.Reporting.Catalogs;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Storages.Catalogs;

partial class ReportRepository
{
	#region 保存草稿
	/// <inheritdoc/>
	protected override ValueTask<State> OnSaveAsync(Guid workspaceId, string reportId, long expectedDraftVersion, Document draft, CancellationToken cancellation)
	{
		var version = checked(expectedDraftVersion + 1);
		Parameter[] parameters =
		[
			new("WorkspaceId", workspaceId.ToString("N")), new("ReportId", reportId),
			new("DraftVersion", version), new("DraftDigest", draft.Digest.Value.ToArray()),
			new("DraftFormat", draft.Format), new("DraftContent", draft.Content.ToArray()),
		];

		if(expectedDraftVersion != 0)
			parameters = [.. parameters, new("Version", expectedDraftVersion)];

		return WriteAsync<State>(async token =>
		{
			// 第一个语句就按版本取得写资格，避免从 SQLite 的旧读快照升级。
			var command = expectedDraftVersion == 0 ? "Reporting.Catalog.CreateDraft" : "Reporting.Catalog.ReplaceDraft";
			if(await _accessor.ExecuteAsync(command, parameters, Options, token) != 1)
				throw Conflict("ReportDraftChanged");

			var current = await this.GetDraftCoreAsync(workspaceId, reportId, token);
			if(current == null || current.State.DraftVersion != version || current.State.DraftDigest != draft.Digest)
				throw InvalidContent();

			return current.State;
		}, cancellation);
	}
	#endregion

	#region 确认发布
	/// <inheritdoc/>
	protected override ValueTask<Receipt> OnCommitAsync(Change change, CancellationToken cancellation) =>
		WriteAsync<Receipt>(token => this.PublishAsync(change, token), cancellation);

	private async ValueTask<Receipt> PublishAsync(Change change, CancellationToken cancellation)
	{
		var request = change.Request;
		var manifest = change.Manifest;
		var expected = request.Expected;
		Parameter[] key = [new("WorkspaceId", expected.WorkspaceId.ToString("N")), new("ReportId", expected.ReportId)];

		if(await _accessor.ExecuteAsync("Reporting.Catalog.LockReport", key, Options, cancellation) != 1)
			throw Conflict("ReportDraftChanged");

		// 竞争者可能刚刚完成同一操作，先查原回执，再看已推进的版本。
		var replay = await this.FindCoreAsync(request, cancellation);
		if(replay != null)
			return replay;

		var current = await this.GetDraftCoreAsync(expected.WorkspaceId, expected.ReportId, cancellation);
		ValidatePublication(current?.State, change);

		Parameter[] publication =
		[
			.. key, new("PublicationVersion", manifest.PublicationVersion), new("DependencyDigest", manifest.DependencyDigest.Value.ToArray()),
			new("EngineVersion", manifest.EngineVersion), new("DraftVersion", expected.DraftVersion),
			new("DraftDigest", expected.DraftDigest.Value.ToArray()), new("ExpectedPublicationVersion", expected.PublicationVersion),
		];

		if(await _accessor.ExecuteAsync("Reporting.Catalog.Publish", publication, Options, cancellation) != 1)
			throw Conflict("ReportPublicationChanged");

		await this.ReplaceDependenciesAsync(key, manifest, cancellation);
		var receipt = Receipt.Restore(request, manifest.PublicationVersion, manifest.DependencyDigest, DateTimeOffset.UtcNow);
		await this.RegisterAsync(key, request, receipt, cancellation);
		return receipt;
	}

	private async ValueTask ReplaceDependenciesAsync(Parameter[] key, ReportManifest manifest, CancellationToken cancellation)
	{
		await _accessor.ExecuteAsync("Reporting.Catalog.ClearUses", key, Options, cancellation);
		await _accessor.ExecuteAsync("Reporting.Catalog.ClearDependencies", key, Options, cancellation);

		foreach(var item in manifest.Dependencies)
		{
			await this.InsertAsync("Reporting.Catalog.AddDependency",
			[
				.. key, new("Kind", (short)item.Identity.Kind), new("DependencyId", item.Identity.Id),
				new("DependencyRevision", item.Identity.Revision ?? 0), new("Digest", item.Digest.Value.ToArray()),
			], cancellation);
		}

		for(int i = 0; i < manifest.Uses.Length; i++)
		{
			var usage = manifest.Uses[i];
			var path = EncodePath(usage.Path);
			await this.InsertAsync("Reporting.Catalog.AddUse",
			[
				.. key, new("Ordinal", i), new("Kind", (short)usage.Target.Kind), new("DependencyId", usage.Target.Id),
				new("DependencyRevision", usage.Target.Revision ?? 0), new("Path", path), new("PathDigest", SHA256.HashData(path)),
			], cancellation);
		}
	}

	private async ValueTask RegisterAsync(Parameter[] key, Request request, Receipt receipt, CancellationToken cancellation)
	{
		Parameter[] audit =
		[
			.. key, new("ActorId", _actorId), new("OperationId", request.OperationId.ToString("N")),
			new("PublicationVersion", receipt.PublicationVersion), new("PublishedTime", receipt.PublishedTime.UtcTicks),
		];

		await this.InsertAsync("Reporting.Catalog.AddReceipt",
		[
			.. audit, new("DraftVersion", request.Expected.DraftVersion), new("DraftDigest", request.Expected.DraftDigest.Value.ToArray()),
			new("ExpectedPublicationVersion", request.Expected.PublicationVersion),
			// Receipt.Restore 已核实指定的摘要与实际摘要一致。显式保留未指定与指定相同值两种意图。
			new("HasExpectedDependencyDigest", request.ExpectedDependencyDigest.HasValue ? 1 : 0),
			new("DependencyDigest", receipt.DependencyDigest.Value.ToArray()),
		], cancellation);

		await this.InsertAsync("Reporting.Catalog.AddAudit", audit, cancellation);
	}

	private async ValueTask InsertAsync(string command, Parameter[] parameters, CancellationToken cancellation)
	{
		if(await _accessor.ExecuteAsync(command, parameters, Options, cancellation) != 1)
			throw InvalidContent();
	}
	#endregion
}
