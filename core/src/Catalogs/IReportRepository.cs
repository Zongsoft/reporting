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

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Catalogs;

/// <summary>按可信宿主绑定的工作区权限和操作者读取、保存并发布报表。</summary>
public interface IReportRepository
{
	/// <summary>获取当前仓储对报表目录提供的存储保证。</summary>
	Capabilities Features { get; }

	#region 仓储方法
	/// <summary>读取当前草稿及其目录状态，不存在时返回空引用。</summary>
	ValueTask<IDraft?> GetDraftAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default);

	/// <summary>按草稿版本保存原始正文，首次创建时预期版本为零。返回保存后的状态。</summary>
	ValueTask<State> SaveAsync(Guid workspaceId, string reportId, long expectedDraftVersion, IReportDescriptor source, CancellationToken cancellation = default);

	/// <summary>读取当前发布稿及其依赖清单，尚未发布时返回空引用。</summary>
	ValueTask<IPublication?> GetPublicationAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default);

	/// <summary>按原操作者和原始意图核实发布回执，未查到返回空引用。同号异参必须拒绝。</summary>
	ValueTask<Receipt?> FindAsync(Request request, CancellationToken cancellation = default);

	/// <summary>复核操作和版本条件，原子替换当前发布稿及其清单并登记成功回执。</summary>
	/// <remarks>提交已受理后必须核实决议。无法确认时以 ReportCommitUndetermined 报告，不得将用户取消解释为已回滚。</remarks>
	ValueTask<Receipt> CommitAsync(Change change, CancellationToken cancellation = default);
	#endregion

	#region 存储能力
	/// <summary>声明当前目录所能保证的写入与保留边界。</summary>
	[Flags]
	public enum Capabilities
	{
		/// <summary>未声明可选能力。</summary>
		None = 0,
		/// <summary>草稿、发布和回执可跨进程重启保留。</summary>
		Persistent = 1,
		/// <summary>发布事务同时登记独立的审计记录。</summary>
		PublicationAudit = 2,
		/// <summary>支持多个主机同时写入同一个目录。</summary>
		MultiHost = 4,
	}
	#endregion

	#region 嵌套接口
	/// <summary>按读取时观察到的草稿版本和摘要打开原始正文。</summary>
	public interface IDraft : IReportDescriptor
	{
		/// <summary>获取本次读取时的目录状态。</summary>
		State State { get; }
	}

	/// <summary>仅在当前发布身份仍匹配时打开已发布的正文。</summary>
	public interface IPublication : IReportDescriptor
	{
		/// <summary>获取当前发布清单。</summary>
		ReportManifest Manifest { get; }
	}

	/// <summary>可选的轻量核实接口，供计划提供程序复核已知清单。</summary>
	public interface IPublicationVerifier
	{
		/// <summary>检查发布身份、摘要、引擎版本和实际文件格式是否仍然一致。</summary>
		ValueTask<bool> IsCurrentAsync(ReportManifest manifest, string format, CancellationToken cancellation = default);
	}
	#endregion
}
