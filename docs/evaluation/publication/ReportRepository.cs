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
using System.Threading;
using System.Threading.Tasks;

using Zongsoft.Common;
using Zongsoft.Data;
using Zongsoft.Reporting;
using static ReportPublisher;

internal sealed partial class ReportRepository(IDataAccessor data, string connection, string actorId) : IReportRepository, IDisposable
{
	#region 观测与故障注入
	private bool _closed;
	public int BodyReads { get; private set; }
	public int MetadataReads { get; private set; }
	public bool AllowOpen { get; set; } = true;
	public Func<ValueTask>? OnHeader { get; set; }

	public void Dispose() => _closed = true;
	#endregion

	#region 只读投影
	public async ValueTask<IReportRepository.IDraft?> GetDraftAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		this.Check(cancellation);
		this.MetadataReads++;
		var row = await data.SelectAsync<DraftRow>("Reporting.Report", Key(workspaceId, reportId),
			"DraftVersion,DraftDigest,DraftFormat,Publication{PublicationVersion}", cancellation).SingleOrDefaultAsync(cancellation);

		if(row == null)
			return null;

		var state = new State(workspaceId, reportId, row.DraftVersion, new Checksum("SHA256", row.DraftDigest),
			row.Publication?.PublicationVersion ?? 0);
		return new DraftDescriptor(this, state, row.DraftFormat);
	}
	#endregion

	#region 条件打开
	private async ValueTask<Stream> OpenAsync(State state, string format, CancellationToken cancellation)
	{
		this.CheckOpen(cancellation);
		var filter = Key(state.WorkspaceId, state.ReportId) & Condition.Equal("DraftVersion", state.DraftVersion) &
			Condition.Equal("DraftFormat", format) & Condition.Equal("DraftDigest", state.DraftDigest.Value.ToArray());
		this.BodyReads++;
		var row = await data.SelectAsync<Body>("Reporting.Report", filter, "DraftContent", cancellation).SingleOrDefaultAsync(cancellation);
		return Verified(row?.DraftContent, state.DraftDigest, "ReportDraftChanged", cancellation);
	}

	private async ValueTask<Stream> OpenAsync(ReportManifest manifest, string format, CancellationToken cancellation)
	{
		this.CheckOpen(cancellation);
		var criteria = Key(manifest.WorkspaceId, manifest.ReportId) & Condition.Equal("PublicationVersion", manifest.PublicationVersion) &
			Condition.Equal("EngineVersion", manifest.EngineVersion) & Condition.Equal("Format", format) &
			Condition.Equal("DefinitionDigest", manifest.DefinitionDigest.Value.ToArray()) &
			Condition.Equal("DependencyDigest", manifest.DependencyDigest.Value.ToArray());
		this.BodyReads++;
		var result = await data.SelectAsync<Body>("Reporting.ReportPublication", criteria, "Content", cancellation).SingleOrDefaultAsync(cancellation);
		return Verified(result?.Content, manifest.DefinitionDigest, "ReportPublicationChanged", cancellation);
	}

	private static Stream Verified(byte[]? content, Checksum digest, string conflict, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		if(content == null)
			throw new OperationException(conflict, null);

		if(content.Length is 0 or > 1024 * 1024 || !digest.Verify(content))
			throw new InvalidDataException();

		return new MemoryStream(content, false);
	}

	private void CheckOpen(CancellationToken cancellation)
	{
		this.Check(cancellation);

		if(!this.AllowOpen)
			throw new UnauthorizedAccessException();
	}

	private void Check(CancellationToken cancellation)
	{
		ObjectDisposedException.ThrowIf(_closed, this);
		cancellation.ThrowIfCancellationRequested();
	}

	private static ConditionCollection Key(Guid workspaceId, string reportId) =>
		Condition.Equal("WorkspaceId", workspaceId.ToString("N")) & Condition.Equal("ReportId", reportId);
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

	public sealed class DraftRow
	{
		public long DraftVersion { get; set; }
		public byte[] DraftDigest { get; set; } = [];
		public string DraftFormat { get; set; } = string.Empty;
		public PublicationRow? Publication { get; set; }
	}

	public sealed class Body
	{
		public byte[]? DraftContent { get; set; }
		public byte[]? Content { get; set; }
	}
	#endregion
}
