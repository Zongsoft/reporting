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
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Catalogs;

/// <summary>在一个已授权的仓储作用域内发布当前草稿。</summary>
public sealed partial class ReportPublisher
{
	#region 成员变量
	private readonly IReportRepository _repository;
	private readonly ReportCompiler.Dependencies _dependencies;
	#endregion

	#region 构造函数
	/// <summary>以受信宿主提供的发布仓储及固定批准项创建发布器。</summary>
	/// <param name="repository">当前操作者的仓储作用域。</param>
	/// <param name="dependencies">本次允许使用的依赖，默认不批准任何外部依赖。</param>
	public ReportPublisher(IReportRepository repository, ReportCompiler.Dependencies? dependencies = null)
	{
		_repository = repository ?? throw new ArgumentNullException(nameof(repository));
		_dependencies = dependencies ?? ReportCompiler.Dependencies.Empty;
	}
	#endregion

	#region 发布方法
	/// <summary>按发起人最初观察到的目录状态和操作号发布。</summary>
	/// <param name="expected">发起时的草稿与发布条件。</param>
	/// <param name="operationId">同一意图的所有尝试共用的操作号。</param>
	/// <param name="expectedDependencyDigest">可选的审核依赖摘要。</param>
	/// <param name="cancellation">取消令牌。</param>
	/// <returns>原操作的发布结果。</returns>
	public ValueTask<Result> PublishAsync(State expected, Guid operationId, Checksum? expectedDependencyDigest = null,
		CancellationToken cancellation = default) => this.PublishAsync(new Request(expected, operationId, expectedDependencyDigest), cancellation);

	/// <summary>先核实原请求，再准备并条件替换当前发布稿。未决结果只能使用原请求核实。</summary>
	/// <param name="request">不可变的原始请求。</param>
	/// <param name="cancellation">取消令牌。</param>
	/// <returns>已确认的回执或带有原因的非成功结果。</returns>
	public async ValueTask<Result> PublishAsync(Request request, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		cancellation.ThrowIfCancellationRequested();
		Change change;

		try
		{
			if(await _repository.FindAsync(request, cancellation) is { } receipt)
				return Result.Confirm(request, receipt);

			change = await Change.PrepareAsync(this, request, cancellation);
		}
		catch(ReportDefinitionException error)
		{
			return Result.Reject(request, "ReportDefinitionInvalid", error.Diagnostics);
		}
		catch(InvalidDataException)
		{
			return Result.Reject(request, "ReportContentInvalid");
		}
		catch(OperationException error) when(error.Reason is "ReportDraftChanged" or "ReportPublicationChanged")
		{
			// 相同意图可能在首次核实和打开正文之间完成，不能按新稿重新准备。
			try
			{
				var receipt = await _repository.FindAsync(request, cancellation);
				return receipt == null ? Result.Reject(request, error.Reason) : Result.Confirm(request, receipt);
			}
			catch(OperationException conflict) when(conflict.Reason == "ReportOperationConflict")
			{
				return Result.Reject(request, conflict.Reason);
			}
		}
		catch(OperationException error) when(error.Reason is "ReportOperationConflict" or "ReportDependencyChanged")
		{
			return Result.Reject(request, error.Reason);
		}

		cancellation.ThrowIfCancellationRequested();

		try
		{
			// 受理后的决议由仓储核实，成功返回后不再按调用方取消令牌改判。
			var receipt = await _repository.CommitAsync(change, cancellation);
			return Result.Confirm(request, receipt);
		}
		catch(OperationException error) when(error.Reason is "ReportOperationConflict" or "ReportDraftChanged" or "ReportPublicationChanged" or
			"ReportDependencyChanged" or "ReportReceiptLimit" or "ReportCommitAborted" or "ReportCommitUndetermined")
		{
			return Result.Reject(request, error.Reason);
		}
	}
	#endregion

	#region 内部方法
	internal static void ValidateIdentity(Guid workspaceId, string reportId)
	{
		if(workspaceId == Guid.Empty)
			throw new ArgumentException(Properties.Resources.Catalog_InvalidIdentity_Message, nameof(workspaceId));
		if(!DefinitionUtility.IsReference(reportId) || reportId.Length > 128)
			throw new ArgumentException(Properties.Resources.Catalog_InvalidIdentity_Message, nameof(reportId));
	}

	internal static OperationException Conflict(string reason) => new(reason, string.Format(Properties.Resources.Catalog_Conflict_Message, reason));

	private static Checksum Validate(Checksum digest) => digest.Name == "SHA256" && digest.Value.Length == 32 ?
		new Checksum("SHA256", digest.Value.ToArray()) : throw new ArgumentException(Properties.Resources.Catalog_InvalidContent_Message, nameof(digest));
	#endregion

	#region 发布准备
	/// <summary>由发布器对实际草稿完成读取、编译与审核摘要核实后交给仓储的变更。</summary>
	public sealed class Change
	{
		private Change(IReportRepository repository, Request request, ReportManifest manifest)
		{
			this.Repository = repository;
			this.Request = request;
			this.Manifest = manifest;
		}

		internal IReportRepository Repository { get; }
		/// <summary>获取最初的操作意图。</summary>
		public Request Request { get; }
		/// <summary>获取当前草稿和实际引用的固定依赖所生成的新清单。</summary>
		public ReportManifest Manifest { get; }

		internal static async ValueTask<Change> PrepareAsync(ReportPublisher publisher, Request request, CancellationToken cancellation)
		{
			var expected = request.Expected;
			var draft = await publisher._repository.GetDraftAsync(expected.WorkspaceId, expected.ReportId, cancellation);

			if(draft == null || !draft.State.HasSameDraft(expected))
				throw Conflict("ReportDraftChanged");
			if(draft.State.PublicationVersion != expected.PublicationVersion)
				throw Conflict("ReportPublicationChanged");

			var source = await ReportDefinitionReader.ReadVerifiedAsync(draft, expected.DraftDigest, cancellation);
			if(!source.Succeeded)
				throw new ReportDefinitionException(source.Diagnostics);

			var compiled = ReportCompiler.Compile(source.Definition, publisher._dependencies, cancellation);
			if(!compiled.Succeeded)
				throw new ReportDefinitionException(compiled.Diagnostics);
			if(request.ExpectedDependencyDigest is { } digest && digest != compiled.Plan.DependencyDigest)
				throw Conflict("ReportDependencyChanged");

			var manifest = ReportManifest.Create(expected, ReportCompiler.EngineVersion, compiled.Plan);
			cancellation.ThrowIfCancellationRequested();
			return new(publisher._repository, request, manifest);
		}

		public override string ToString() => this.Request.ToString();
	}
	#endregion
}
