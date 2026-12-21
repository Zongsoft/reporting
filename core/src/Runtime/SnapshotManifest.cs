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

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Zongsoft.Reporting.Runtime;

/// <summary>提供一次运行产生的快照的逻辑视图。查看和下载前由宿主核验报表查看权限。</summary>
public sealed partial class SnapshotManifest : IEquatable<SnapshotManifest>
{
	#region 私有变量
	private readonly Dictionary<string, int> _positions;
	#endregion

	#region 构造函数
	/// <summary>根据运行身份和报表声明顺序构建快照清单。</summary>
	/// <param name="workspaceId">工作区标识。</param>
	/// <param name="runId">产生快照的运行标识。</param>
	/// <param name="snapshotId">快照标识。</param>
	/// <param name="reportId">目录中的报表标识。</param>
	/// <param name="revision">生成快照时使用的报表发布号。</param>
	/// <param name="results">已初始化的命名结果集合，静态报表允许空集合。</param>
	public SnapshotManifest(Guid workspaceId, Guid runId, Guid snapshotId, string reportId, int revision,
		ImmutableArray<SnapshotResult> results)
	{
		if(workspaceId == Guid.Empty || runId == Guid.Empty || snapshotId == Guid.Empty)
			throw new ArgumentException(Properties.Resources.Snapshot_InvalidIdentifiers_Message);

		ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(revision);

		if(results.IsDefault)
			throw new ArgumentException(Properties.Resources.Snapshot_ResultsRequired_Message, nameof(results));

		_positions = new(results.Length, StringComparer.Ordinal);

		for(int i = 0; i < results.Length; i++)
		{
			var result = results[i];
			ArgumentNullException.ThrowIfNull(result, nameof(results));

			if(!_positions.TryAdd(result.Name, i))
				throw new ArgumentException(string.Format(Properties.Resources.Snapshot_DuplicateResult_Message, result.Name), nameof(results));
		}

		this.WorkspaceId = workspaceId;
		this.RunId = runId;
		this.SnapshotId = snapshotId;
		this.ReportId = reportId;
		this.Revision = revision;
		this.Results = results;
	}
	#endregion

	#region 公共属性
	/// <summary>获取工作区标识。</summary>
	public Guid WorkspaceId { get; }
	/// <summary>获取产生快照的运行标识。</summary>
	public Guid RunId { get; }
	/// <summary>获取快照标识。</summary>
	public Guid SnapshotId { get; }
	/// <summary>获取目录中的报表标识。</summary>
	public string ReportId { get; }
	/// <summary>获取生成快照时使用的报表发布号。</summary>
	public int Revision { get; }
	/// <summary>获取按声明顺序排列的结果清单。</summary>
	public ImmutableArray<SnapshotResult> Results { get; }
	#endregion

	#region 公共方法
	/// <summary>按区分大小写的名称查找一份结果描述。</summary>
	public bool TryGetResult(string name, [NotNullWhen(true)] out SnapshotResult? result)
	{
		result = _positions.TryGetValue(name, out var ordinal) ? this.Results[ordinal] : null;
		return result != null;
	}
	#endregion

	#region 重写方法
	public bool Equals(SnapshotManifest? other) => ReferenceEquals(this, other) || other is not null &&
		this.WorkspaceId == other.WorkspaceId && this.RunId == other.RunId && this.SnapshotId == other.SnapshotId &&
		this.ReportId == other.ReportId && this.Revision == other.Revision && this.Results.AsSpan().SequenceEqual(other.Results.AsSpan());

	public override bool Equals(object? obj) => obj is SnapshotManifest other && this.Equals(other);

	public override int GetHashCode()
	{
		var hash = new HashCode();
		hash.Add(this.WorkspaceId);
		hash.Add(this.RunId);
		hash.Add(this.SnapshotId);
		hash.Add(this.ReportId);
		hash.Add(this.Revision);

		foreach(var result in this.Results)
			hash.Add(result);

		return hash.ToHashCode();
	}

	public override string ToString() => $"{this.ReportId}@{this.Revision} [{this.SnapshotId:N}]";
	#endregion

	#region 符号重载
	/// <summary>判断两份清单是否相等。</summary>
	public static bool operator ==(SnapshotManifest? left, SnapshotManifest? right) => Equals(left, right);
	/// <summary>判断两份清单是否不同。</summary>
	public static bool operator !=(SnapshotManifest? left, SnapshotManifest? right) => !(left == right);
	#endregion
}
