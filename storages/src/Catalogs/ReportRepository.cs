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

using Zongsoft.Data;
using Zongsoft.Common;
using Zongsoft.Data.Transactions;
using Zongsoft.Reporting.Catalogs;

namespace Zongsoft.Reporting.Storages.Catalogs;

/// <summary>使用宿主的命名访问器和已核实的操作者标识访问单机报表目录。</summary>
public sealed partial class ReportRepository : ReportRepositoryBase, IReportAuditRepository
{
	#region 私有字段
	private readonly IDataAccess _accessor;
	private readonly string _actorId;
	#endregion

	#region 构造函数
	/// <summary>借用指向同一个权威库的访问器。宿主负责访问授权和访问器的生命周期。</summary>
	public ReportRepository(IDataAccess accessor, string actorId)
	{
		ArgumentNullException.ThrowIfNull(accessor);
		ValidateActor(actorId);
		_accessor = accessor;
		_actorId = actorId;
	}
	#endregion

	#region 公共属性
	/// <inheritdoc/>
	public override IReportRepository.Capabilities Features => IReportRepository.Capabilities.Persistent | IReportRepository.Capabilities.PublicationAudit;
	#endregion

	#region 审计读取
	async ValueTask<IReportAuditRepository.Entry?> IReportAuditRepository.GetAsync(Guid workspaceId, string reportId, int publicationVersion, CancellationToken cancellation)
	{
		ValidateIdentity(workspaceId, reportId);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(publicationVersion);
		CheckScope(cancellation);
		Parameter[] parameters = [new("WorkspaceId", workspaceId.ToString("N")), new("ReportId", reportId), new("PublicationVersion", publicationVersion)];
		var row = await _accessor.ExecuteAsync<AuditRow>("Reporting.Catalog.GetAudit", parameters, Options, cancellation).SingleOrDefaultAsync(cancellation);

		cancellation.ThrowIfCancellationRequested();
		if(row == null)
			return null;

		if(string.IsNullOrEmpty(row.ActorId) || !Guid.TryParseExact(row.OperationId, "N", out var operationId) ||
			operationId == Guid.Empty || row.PublishedTime <= 0 || row.PublishedTime > DateTimeOffset.MaxValue.UtcTicks)
			throw InvalidContent();

		return new(workspaceId, reportId, publicationVersion, row.ActorId, operationId, new DateTimeOffset(row.PublishedTime, TimeSpan.Zero));
	}

	private sealed class AuditRow
	{
		public string? ActorId { get; set; }
		public string? OperationId { get; set; }
		public long PublishedTime { get; set; }
	}
	#endregion

	#region 工作单元
	private static DataExecuteOptions Options => new() { Strict = true };

	private static void CheckScope(CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		if(Transaction.Current != null)
			throw new InvalidOperationException(Properties.Resources.Catalog_Ambient_Message);
	}

	private static async ValueTask<T> WriteAsync<T>(Func<CancellationToken, ValueTask<T>> write, CancellationToken cancellation) where T : class
	{
		CheckScope(cancellation);
		await using var transaction = new Transaction();
		TransactionCompletion? completion;
		T? candidate = null;

		try
		{
			candidate = await write(cancellation);
			completion = await transaction.CommitAsync(cancellation);
		}
		catch(Exception error)
		{
			// 只有在尚未受理终结请求时才允许主动回滚，回滚不能再被调用方取消。
			if(!transaction.Context.IsCompletionRequested)
			{
				try
				{
					completion = await transaction.RollbackAsync(error);
				}
				catch(Exception rollback)
				{
					// RollbackAsync(error) 已经把原始异常和回滚故障合并。
					throw Decision(transaction.Context.Completion, rollback);
				}

				if(completion.Status == TransactionStatus.Aborted && error is OperationCanceledException or
					OperationException { Reason: "ReportOperationConflict" or "ReportDraftChanged" or "ReportPublicationChanged" })
					throw;

				throw Decision(completion, error);
			}

			// 终结通知异常不推翻已确认的物理提交。
			completion = transaction.Context.Completion;
			if(!Committed(completion))
				throw Decision(completion, error);
		}

		if(candidate == null || !Committed(completion))
			throw Decision(completion, completion?.Exception);

		return candidate;
	}

	private static bool Committed(TransactionCompletion? completion) => completion is
	{
		IsRoot: true,
		Status: TransactionStatus.Committed,
		Enlistments: [{ Status: TransactionStatus.Committed }],
	};

	private static OperationException Decision(TransactionCompletion? completion, Exception? error)
	{
		var reason = completion is { IsRoot: true, Status: TransactionStatus.Aborted } ? "ReportCommitAborted" : "ReportCommitUndetermined";
		return new OperationException(reason, string.Format(Properties.Resources.Catalog_Decision_Message, reason), error);
	}
	#endregion
}
