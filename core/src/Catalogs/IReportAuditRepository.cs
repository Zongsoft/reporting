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

/// <summary>按已经获准的报表范围核实发布事实。审计写入由发布仓储在自己的事务中完成。</summary>
public interface IReportAuditRepository
{
	/// <summary>按工作区、报表标识和发布序号读取审计记录。未登记时返回空引用。</summary>
	ValueTask<Entry?> GetAsync(Guid workspaceId, string reportId, int publicationVersion, CancellationToken cancellation = default);

	/// <summary>已提交的发布操作。仅包含审计信息，不提供正文和重新发布的能力。</summary>
	public sealed class Entry
	{
		#region 构造函数
		/// <summary>由存储的操作标识、操作者和提交时间还原发布记录。</summary>
		public Entry(Guid workspaceId, string reportId, int publicationVersion, string actorId, Guid operationId, DateTimeOffset publishedTime)
		{
			ReportPublisher.ValidateIdentity(workspaceId, reportId);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(publicationVersion);
			ReportRepositoryBase.ValidateActor(actorId);

			if(operationId == Guid.Empty)
				throw new ArgumentException(Properties.Resources.Catalog_InvalidReceipt_Message, nameof(operationId));
			if(publishedTime == default || publishedTime.Offset != TimeSpan.Zero)
				throw new ArgumentException(Properties.Resources.Catalog_InvalidReceipt_Message, nameof(publishedTime));

			this.WorkspaceId = workspaceId;
			this.ReportId = reportId;
			this.PublicationVersion = publicationVersion;
			this.ActorId = actorId;
			this.OperationId = operationId;
			this.PublishedTime = publishedTime;
		}
		#endregion

		#region 公共属性
		/// <summary>获取工作区标识。</summary>
		public Guid WorkspaceId { get; }
		/// <summary>获取报表标识。</summary>
		public string ReportId { get; }
		/// <summary>获取发布序号。</summary>
		public int PublicationVersion { get; }
		/// <summary>获取发布人的稳定标识。</summary>
		public string ActorId { get; }
		/// <summary>获取原操作标识。</summary>
		public Guid OperationId { get; }
		/// <summary>获取 UTC 发布时间。</summary>
		public DateTimeOffset PublishedTime { get; }

		public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}@{this.PublicationVersion} [{this.OperationId:N}]";
		#endregion
	}
}
