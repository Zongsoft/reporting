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

using Zongsoft.Reporting.Runtime;

namespace Zongsoft.Reporting.Rendering;

/// <summary>标识一次指定输出的渲染尝试。接收者须在读取数据前复核授权。</summary>
/// <param name="workspaceId">工作区标识。</param>
/// <param name="runId">报表运行标识。</param>
/// <param name="outputId">待生成的输出标识。</param>
/// <param name="snapshotId">允许使用的快照标识。</param>
/// <param name="reportId">目录中的报表标识。</param>
/// <param name="revision">报表修订号。</param>
/// <param name="format">输出格式标识。</param>
/// <param name="attempt">从一开始的输出尝试序号。</param>
public sealed class RenderRequest(Guid workspaceId, Guid runId, Guid outputId, Guid snapshotId,
	string reportId, int revision, string format, int attempt) : IEquatable<RenderRequest>
{
	#region 公共属性
	/// <summary>获取工作区标识。</summary>
	public Guid WorkspaceId { get; } = workspaceId;
	/// <summary>获取报表运行标识。</summary>
	public Guid RunId { get; } = runId;
	/// <summary>获取待生成的输出标识。</summary>
	public Guid OutputId { get; } = outputId;
	/// <summary>获取允许使用的快照标识。</summary>
	public Guid SnapshotId { get; } = snapshotId;
	/// <summary>获取目录中的报表标识。</summary>
	public string ReportId { get; } = reportId;
	/// <summary>获取报表修订号。</summary>
	public int Revision { get; } = revision;
	/// <summary>获取输出格式标识。</summary>
	public string Format { get; } = format;
	/// <summary>获取从一开始的输出尝试序号。</summary>
	public int Attempt { get; } = attempt;
	#endregion

	#region 验证方法
	/// <summary>核对请求、快照和当前输出租约。</summary>
	/// <param name="snapshot">准备读取的快照清单。</param>
	/// <param name="leaseId">宿主领取该输出时取得的租约标识。</param>
	/// <param name="current">宿主复核报表查看权限后的当前租约。权限或租约已撤销时为 <c>null</c>。</param>
	/// <exception cref="InvalidOperationException">请求与快照或有效租约不匹配。</exception>
	public void Validate(SnapshotManifest snapshot, Guid leaseId, OutputLease? current)
	{
		this.ValidateSnapshot(snapshot);

		if(current == null || leaseId == Guid.Empty || current.Id != leaseId ||
			current.Request != this || current.ExpiresAt <= DateTimeOffset.UtcNow)
			throw new InvalidOperationException(Properties.Resources.Output_InvalidLease_Message);
	}

	internal void ValidateSnapshot(SnapshotManifest snapshot)
	{
		ArgumentNullException.ThrowIfNull(snapshot);
		ArgumentException.ThrowIfNullOrWhiteSpace(this.ReportId);
		ArgumentException.ThrowIfNullOrWhiteSpace(this.Format);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.Revision);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.Attempt);

		if(this.WorkspaceId == Guid.Empty || this.RunId == Guid.Empty || this.OutputId == Guid.Empty || this.SnapshotId == Guid.Empty)
			throw new ArgumentException(Properties.Resources.Output_InvalidIdentifiers_Message);

		if(snapshot.WorkspaceId != this.WorkspaceId || snapshot.RunId != this.RunId || snapshot.SnapshotId != this.SnapshotId ||
			snapshot.ReportId != this.ReportId || snapshot.Revision != this.Revision)
			throw new InvalidOperationException(Properties.Resources.Snapshot_RevisionMismatch_Message);
	}
	#endregion

	#region 重写方法
	public bool Equals(RenderRequest? other) => other is not null &&
		this.WorkspaceId == other.WorkspaceId && this.RunId == other.RunId &&
		this.OutputId == other.OutputId && this.SnapshotId == other.SnapshotId &&
		this.ReportId == other.ReportId && this.Revision == other.Revision &&
		this.Format == other.Format && this.Attempt == other.Attempt;
	public override bool Equals(object? obj) => obj is RenderRequest other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.RunId, this.OutputId, this.SnapshotId,
		this.ReportId, this.Revision, this.Format, this.Attempt);
	public override string ToString() => $"{this.ReportId}@{this.Revision} {this.Format} {this.OutputId:N}#{this.Attempt}";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(RenderRequest? left, RenderRequest? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(RenderRequest? left, RenderRequest? right) => !(left == right);
	#endregion
}
