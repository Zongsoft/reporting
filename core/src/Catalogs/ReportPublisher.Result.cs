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

using Zongsoft.Common;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Catalogs;

partial class ReportPublisher
{
	#region 成功回执
	/// <summary>一次已确认提交的事实。回执不持有正文、依赖清单或历史稿。</summary>
	public sealed class Receipt
	{
		#region 构造函数
		private readonly Request _request;

		private Receipt(Request original, int publicationVersion, Checksum dependencyDigest, DateTimeOffset publishedTime)
		{
			_request = original;
			this.PublicationVersion = publicationVersion;
			this.DependencyDigest = Validate(dependencyDigest);
			this.PublishedTime = publishedTime;
		}
		#endregion

		#region 公共属性
		/// <summary>获取原操作号。</summary>
		public Guid OperationId => _request.OperationId;
		/// <summary>获取所属工作区标识。</summary>
		public Guid WorkspaceId => _request.Expected.WorkspaceId;
		/// <summary>获取所属报表标识。</summary>
		public string ReportId => _request.Expected.ReportId;
		/// <summary>获取提交成功时的发布序号。</summary>
		public int PublicationVersion { get; }
		/// <summary>获取提交时的实际依赖摘要。</summary>
		public Checksum DependencyDigest { get; }
		/// <summary>获取提交时的 UTC 时间。</summary>
		public DateTimeOffset PublishedTime { get; }
		#endregion

		#region 公共方法
		/// <summary>由受信仓储根据已持久化的原始请求和提交事实还原回执。</summary>
		/// <param name="original">从成功记录还原的原始请求。</param>
		/// <param name="publicationVersion">成功写入的发布序号。</param>
		/// <param name="dependencyDigest">实际提交的依赖摘要。</param>
		/// <param name="publishedTime">提交时间，必须为 UTC。</param>
		/// <returns>经过一致性检查的回执。</returns>
		public static Receipt Restore(Request original, int publicationVersion, Checksum dependencyDigest, DateTimeOffset publishedTime)
		{
			ArgumentNullException.ThrowIfNull(original);
			if(publicationVersion <= 0 || publicationVersion - 1 != original.Expected.PublicationVersion ||
				dependencyDigest.Name != "SHA256" || dependencyDigest.Value.Length != 32 ||
				original.ExpectedDependencyDigest is { } expected && expected != dependencyDigest ||
				publishedTime == default || publishedTime.Offset != TimeSpan.Zero)
				throw new InvalidDataException(Properties.Resources.Catalog_InvalidReceipt_Message);

			return new(original, publicationVersion, dependencyDigest, publishedTime);
		}

		/// <summary>按操作号和全部原始条件核实同一意图。</summary>
		public bool Matches(Request request) => _request.Equals(request);
		public override string ToString() => $"{this.OperationId:D} @{this.PublicationVersion}";
		#endregion
	}
	#endregion

	#region 终态与结果
	/// <summary>发布请求的处理结果。</summary>
	public enum Status
	{
		/// <summary>已确认提交或原请求已成功。</summary>
		Committed,
		/// <summary>准备失败或操作被明确拒绝。</summary>
		Failed,
		/// <summary>已确认本次事务回滚。</summary>
		Aborted,
		/// <summary>提交可能已受理，须以原请求核实。</summary>
		Undetermined,
	}

	/// <summary>一次发布尝试的结果，只有已确认提交才包含回执。</summary>
	public sealed class Result
	{
		private Result(Request request, Status status, Receipt? receipt, string? code, ImmutableArray<ReportDiagnostic> diagnostics)
		{
			this.Request = request;
			this.Status = status;
			this.Receipt = receipt;
			this.Code = code;
			this.Diagnostics = diagnostics;
		}

		/// <summary>获取原始意图。</summary>
		public Request Request { get; }
		/// <summary>获取已知终态。</summary>
		public Status Status { get; }
		/// <summary>获取已核实的回执。</summary>
		public Receipt? Receipt { get; }
		/// <summary>获取是否已确认原操作成功。</summary>
		[MemberNotNullWhen(true, nameof(Receipt))]
		public bool Succeeded => this.Receipt != null;
		/// <summary>获取非成功结果的稳定原因码。</summary>
		public string? Code { get; }
		/// <summary>获取定义读取及编译诊断。</summary>
		public ImmutableArray<ReportDiagnostic> Diagnostics { get; }

		internal static Result Confirm(Request request, Receipt? receipt) =>
			receipt != null && receipt.Matches(request) ? new(request, Status.Committed, receipt, null, []) : Reject(request, "ReportCommitUndetermined");

		internal static Result Reject(Request request, string code, ImmutableArray<ReportDiagnostic> diagnostics = default) => new(request, code switch
		{
			"ReportCommitAborted" => Status.Aborted,
			"ReportCommitUndetermined" => Status.Undetermined,
			_ => Status.Failed,
		}, null, code, diagnostics.IsDefault ? [] : diagnostics);

		public override string ToString() => $"{this.Request.OperationId:D} {this.Status} {this.Code}".TrimEnd();
	}
	#endregion
}
