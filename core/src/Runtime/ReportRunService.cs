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

using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Rendering;

namespace Zongsoft.Reporting.Runtime;

/// <summary>宿主核验报表查看权限后，为交互和订阅输出准备渲染请求。</summary>
internal static class ReportRunService
{
	public static RenderRequest PrepareOutput(Guid runId, Guid outputId, ReportRevision report,
		SnapshotManifest snapshot, string format, int attempt = 1)
	{
		ArgumentNullException.ThrowIfNull(report);
		ArgumentNullException.ThrowIfNull(snapshot);

		var request = new RenderRequest(report.WorkspaceId, runId, outputId, snapshot.SnapshotId,
			report.ReportId, report.Revision, format, attempt);
		request.ValidateSnapshot(snapshot);
		return request;
	}
}
