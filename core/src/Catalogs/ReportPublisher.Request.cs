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

namespace Zongsoft.Reporting.Catalogs;

partial class ReportPublisher
{
	#region 目录状态
	/// <summary>表示读取时刻观察到的草稿身份与当前发布序号。</summary>
	public sealed class State : IEquatable<State>
	{
		#region 构造函数
		/// <summary>以目录中真实的草稿条件和发布序号创建状态。</summary>
		/// <param name="workspaceId">工作区标识。</param>
		/// <param name="reportId">区分大小写的报表标识。</param>
		/// <param name="draftVersion">从一开始的草稿版本。</param>
		/// <param name="draftDigest">草稿原始字节的 SHA256。</param>
		/// <param name="publicationVersion">当前发布序号，未发布时为零。</param>
		public State(Guid workspaceId, string reportId, long draftVersion, Checksum draftDigest, int publicationVersion)
		{
			ValidateIdentity(workspaceId, reportId);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(draftVersion);
			ArgumentOutOfRangeException.ThrowIfNegative(publicationVersion);

			this.WorkspaceId = workspaceId;
			this.ReportId = reportId;
			this.DraftVersion = draftVersion;
			this.DraftDigest = Validate(draftDigest);
			this.PublicationVersion = publicationVersion;
		}
		#endregion

		#region 公共属性
		/// <summary>获取工作区标识。</summary>
		public Guid WorkspaceId { get; }
		/// <summary>获取报表标识。</summary>
		public string ReportId { get; }
		/// <summary>获取草稿版本。</summary>
		public long DraftVersion { get; }
		/// <summary>获取草稿原始字节的摘要。</summary>
		public Checksum DraftDigest { get; }
		/// <summary>获取当前发布序号，零表示尚未发布。</summary>
		public int PublicationVersion { get; }
		#endregion

		#region 比较方法
		/// <summary>仅比较报表身份、草稿版本和正文摘要。</summary>
		public bool HasSameDraft(State? other) => other != null && this.WorkspaceId == other.WorkspaceId &&
			this.ReportId == other.ReportId && this.DraftVersion == other.DraftVersion && this.DraftDigest == other.DraftDigest;

		public bool Equals(State? other) => other != null && this.PublicationVersion == other.PublicationVersion && this.HasSameDraft(other);
		public override bool Equals(object? obj) => obj is State other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.ReportId, this.DraftVersion, this.DraftDigest, this.PublicationVersion);
		public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}@{this.DraftVersion}/{this.PublicationVersion}";
		#endregion
	}
	#endregion

	#region 原始意图
	/// <summary>一次发布的全部预期条件，同一操作号重试时必须完整保留。</summary>
	public sealed class Request : IEquatable<Request>
	{
		/// <summary>以原目录状态和调用方分配的操作号创建请求。</summary>
		/// <param name="expected">发起发布时的原始条件。</param>
		/// <param name="operationId">当前报表和操作者范围内的操作号。</param>
		/// <param name="expectedDependencyDigest">预先审核的依赖摘要，省略与显式指定属于不同意图。</param>
		public Request(State expected, Guid operationId, Checksum? expectedDependencyDigest = null)
		{
			if(operationId == Guid.Empty)
				throw new ArgumentException(Properties.Resources.Catalog_InvalidIdentity_Message, nameof(operationId));

			this.Expected = expected ?? throw new ArgumentNullException(nameof(expected));
			this.OperationId = operationId;
			this.ExpectedDependencyDigest = expectedDependencyDigest.HasValue ? Validate(expectedDependencyDigest.Value) : null;
		}

		/// <summary>获取原目录状态。</summary>
		public State Expected { get; }
		/// <summary>获取操作号。</summary>
		public Guid OperationId { get; }
		/// <summary>获取审核要求的依赖摘要。</summary>
		public Checksum? ExpectedDependencyDigest { get; }

		public bool Equals(Request? other) => other != null && this.OperationId == other.OperationId &&
			this.Expected.Equals(other.Expected) && this.ExpectedDependencyDigest == other.ExpectedDependencyDigest;
		public override bool Equals(object? obj) => obj is Request other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.OperationId, this.Expected, this.ExpectedDependencyDigest);
		public override string ToString() => $"{this.OperationId:D} {this.Expected}";
	}
	#endregion
}
