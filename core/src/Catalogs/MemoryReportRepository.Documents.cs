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

using Zongsoft.Common;
using Zongsoft.Reporting.Definitions;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Catalogs;

partial class MemoryReportRepository
{
	#region 条件打开
	private ValueTask<Stream> OpenAsync(State state, string format, CancellationToken cancellation)
	{
		var entry = this.Get(state.WorkspaceId, state.ReportId, cancellation);

		// 发布计数变化不影响同一份草稿，保存相同字节后草稿计数仍须重新核对。
		if(entry == null || entry.State.DraftVersion != state.DraftVersion)
			throw Conflict("ReportDraftChanged");
		if(entry.State.DraftDigest != state.DraftDigest || entry.Draft.Format != format)
			throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);

		return ValueTask.FromResult(entry.Draft.Open(state.DraftDigest, cancellation));
	}

	private ValueTask<Stream> OpenAsync(ReportManifest manifest, string format, CancellationToken cancellation)
	{
		var current = this.GetCurrent(manifest, format, cancellation) ?? throw Conflict("ReportPublicationChanged");
		return ValueTask.FromResult(current.Document.Open(manifest.DefinitionDigest, cancellation));
	}
	#endregion

	#region 描述符
	private sealed class DraftDescriptor(MemoryReportRepository repository, State state, string format) :
		ReportDescriptorBase(state.ReportId, state.ReportId, format), IReportRepository.IDraft
	{
		public State State { get; } = state;
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default) =>
			repository.OpenAsync(this.State, this.Type, cancellation);
	}

	private sealed class PublicationDescriptor(MemoryReportRepository repository, ReportManifest manifest, string format) :
		ReportDescriptorBase(manifest.ReportId, manifest.ReportId, format), IReportRepository.IPublication
	{
		public ReportManifest Manifest { get; } = manifest;
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default) =>
			repository.OpenAsync(this.Manifest, this.Type, cancellation);
	}
	#endregion
}
