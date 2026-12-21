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

using Zongsoft.Data;

// 第 78 稿的内部优化。只核对已验证过的发布身份，仓储公共方法仍完整读取清单。
internal sealed partial class ReportRepository : IReportRepository.IPublicationVerifier
{
	async ValueTask<bool> IReportRepository.IPublicationVerifier.IsCurrentAsync(ReportManifest manifest, string format, CancellationToken cancellation)
	{
		this.Check(cancellation);
		this.MetadataReads++;
		var header = await data.SelectAsync<ManifestRow>("Reporting.ReportPublication", Key(manifest.WorkspaceId, manifest.ReportId), HEADER, cancellation)
			.SingleOrDefaultAsync(cancellation);

		if(this.OnHeader is { } inject)
			await inject();

		cancellation.ThrowIfCancellationRequested();

		if(header == null || header.PublicationVersion > manifest.PublicationVersion)
			return false;

		if(header.PublicationVersion != manifest.PublicationVersion || header.Format != format || header.EngineVersion != manifest.EngineVersion ||
			header.DefinitionDigest == null || !manifest.DefinitionDigest.Value.Span.SequenceEqual(header.DefinitionDigest) ||
			header.DependencyDigest == null || !manifest.DependencyDigest.Value.Span.SequenceEqual(header.DependencyDigest))
			throw new InvalidDataException();

		return true;
	}
}
