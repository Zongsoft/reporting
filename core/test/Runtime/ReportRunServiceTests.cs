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

using System.Text.Json;

using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Rendering;

namespace Zongsoft.Reporting.Tests.Runtime;

public class ReportRunServiceTests
{
	private readonly Guid _workspaceId = Guid.NewGuid();

	[Fact]
	public void MultipleOutputsAndRetriesUseTheSameRevisionAndSnapshot()
	{
		var report = new ReportRevision(_workspaceId, "sales", 3);
		var snapshot = new SnapshotManifest(report.WorkspaceId, Guid.NewGuid(), Guid.NewGuid(), report.ReportId, report.Revision, []);
		var run = snapshot.RunId;
		var pdf = ReportRunService.PrepareOutput(run, Guid.NewGuid(), report, snapshot, "pdf");
		var retry = ReportRunService.PrepareOutput(run, pdf.OutputId, report, snapshot, "pdf", 2);
		var sheet = ReportRunService.PrepareOutput(run, Guid.NewGuid(), report, snapshot, "xlsx");

		Assert.Equal(new RenderRequest(pdf.WorkspaceId, pdf.RunId, pdf.OutputId, pdf.SnapshotId, pdf.ReportId, pdf.Revision, pdf.Format, 2), retry);
		Assert.NotEqual(pdf.OutputId, sheet.OutputId);
		Assert.Equal(pdf.SnapshotId, sheet.SnapshotId);
		Assert.Equal(pdf, JsonSerializer.Deserialize<RenderRequest>(JsonSerializer.Serialize(pdf)));
		Assert.Same(typeof(Module).Assembly, typeof(RenderRequest).Assembly);
		Assert.Equal("Zongsoft.Reporting.Catalogs", typeof(ReportRevision).Namespace);
		Assert.Equal("Zongsoft.Reporting.Runtime", typeof(ReportRunService).Namespace);
	}

	[Fact]
	public void RejectsOtherWorkspacesReportsAndRevisionsBeforeDispatch()
	{
		var report = new ReportRevision(_workspaceId, "sales", 3);
		var snapshot = new SnapshotManifest(report.WorkspaceId, Guid.NewGuid(), Guid.NewGuid(), report.ReportId, report.Revision, []);
		Assert.Throws<InvalidOperationException>(() => ReportRunService.PrepareOutput(Guid.NewGuid(), Guid.NewGuid(), report, snapshot, "pdf"));
		Assert.Throws<InvalidOperationException>(() => Prepare(new(Guid.NewGuid(), report.ReportId, report.Revision)));
		Assert.Throws<InvalidOperationException>(() => Prepare(new(report.WorkspaceId, "Sales", report.Revision)));
		Assert.Throws<InvalidOperationException>(() => Prepare(new(report.WorkspaceId, report.ReportId, 4)));

		RenderRequest Prepare(ReportRevision revision) =>
			ReportRunService.PrepareOutput(snapshot.RunId, Guid.NewGuid(), revision, snapshot, "pdf");
	}
}
