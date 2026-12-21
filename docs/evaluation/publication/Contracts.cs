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

using System;
using System.IO;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;

using Zongsoft.Common;
using Zongsoft.Reporting;
using Zongsoft.Reporting.Definitions;
using static ReportPublisher;

// 第 76 稿只在目录契约中细分角色，普通文件继续使用原有 IReportDescriptor。
internal interface IReportRepository
{
	#region 仓储方法
	ValueTask<IDraft?> GetDraftAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default);
	ValueTask<State> SaveAsync(Guid workspaceId, string reportId, long expectedDraftVersion, IReportDescriptor source, CancellationToken cancellation = default);
	ValueTask<IPublication?> GetPublicationAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default);
	ValueTask<Receipt?> FindAsync(Request request, CancellationToken cancellation = default);
	ValueTask<Receipt> CommitAsync(Change change, CancellationToken cancellation = default);
	#endregion

	#region 嵌套接口
	public interface IDraft : IReportDescriptor
	{
		State State { get; }
	}

	public interface IPublication : IReportDescriptor
	{
		ReportManifest Manifest { get; }
	}

	// 第 78 稿的可选能力，独立于仓储的五个操作。
	public interface IPublicationVerifier
	{
		ValueTask<bool> IsCurrentAsync(ReportManifest manifest, string format, CancellationToken cancellation = default);
	}
	#endregion
}

internal sealed partial class ReportPublisher
{
	// 只认识宿主供数和一条事先确定的共享引用。只演示成功准备路径和过期冲突。
	public sealed class Change
	{
		#region 构造函数
		private Change(Request request, ReportManifest manifest)
		{
			this.Request = request;
			this.Manifest = manifest;
		}
		#endregion

		#region 公共属性
		public Request Request { get; }
		public ReportManifest Manifest { get; }
		#endregion

		#region 准备方法
		internal static async ValueTask<Change> PrepareAsync(IReportRepository repository, Request request, CancellationToken cancellation = default)
		{
			var state = request.Expected;
			var descriptor = await repository.GetDraftAsync(state.WorkspaceId, state.ReportId, cancellation) ??
				throw new OperationException("ReportDraftChanged", null);
			var current = descriptor.State;

			if(!current.HasSameDraft(state))
				throw new OperationException("ReportDraftChanged", null);

			if(current.PublicationVersion != state.PublicationVersion)
				throw new OperationException("ReportPublicationChanged", null);

			var read = await ReportDefinitionReader.ReadAsync(descriptor, cancellation);

			if(read.Definition?.Datasets.Count != 1)
				throw new InvalidDataException();

			var dataset = read.Definition.Datasets[0];
			ImmutableArray<ReportManifest.Dependency> dependencies = [];
			ImmutableArray<ReportManifest.Use> uses = [];

			if(dataset.Binding is DatasetBinding.Shared { Reference: "catalog/store-sales", Revision: 3 })
			{
				var key = new ReportManifest.Key(ReportManifest.Kind.Query, "S42");
				dependencies = [new(key, Checksum.Compute("SHA256", "approved-store-sales"u8))];
				uses = [new([dataset.Name], key)];
			}
			else if(dataset.Binding is not DatasetBinding.Supplied)
				throw new InvalidDataException();

			var manifest = ReportManifest.Create(state, dependencies, uses);

			if(request.ExpectedDependencyDigest is { } expected && expected != manifest.DependencyDigest)
				throw new OperationException("ReportDependencyChanged", null);

			return new Change(request, manifest);
		}
		#endregion
	}
}
