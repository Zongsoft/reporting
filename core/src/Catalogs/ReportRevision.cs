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

namespace Zongsoft.Reporting.Catalogs;

/// <summary>Identifies a fixed report revision within its workspace.</summary>
internal sealed class ReportRevision(Guid workspaceId, string reportId, int revision) : IEquatable<ReportRevision>
{
	public Guid WorkspaceId { get; } = workspaceId;
	public string ReportId { get; } = reportId;
	public int Revision { get; } = revision;

	public bool Equals(ReportRevision? other) => other is not null &&
		this.WorkspaceId == other.WorkspaceId && this.ReportId == other.ReportId && this.Revision == other.Revision;
	public override bool Equals(object? obj) => obj is ReportRevision other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.ReportId, this.Revision);
	public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}@{this.Revision}";

	public static bool operator ==(ReportRevision? left, ReportRevision? right) => Equals(left, right);
	public static bool operator !=(ReportRevision? left, ReportRevision? right) => !(left == right);
}
