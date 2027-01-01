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
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Zongsoft.Data;
using Zongsoft.Services;
using Zongsoft.Data.Transactions;

#region 服务注册
// 评审工程中的运行时与存储注册器由同一次扫描发现。正式实现分属两个程序集。
internal sealed class RuntimeRegistration : IServiceRegistration
{
	public void Register(IServiceCollection services, IConfiguration configuration)
	{
		services.TryAddSingleton(static provider =>
			new ReportPlanProvider(provider.GetRequiredService<IServiceScopeFactory>()));
		services.TryAddScoped<IReportRunner>(static provider =>
			new ReportRunner(provider.GetRequiredService<ReportPlanProvider>(), provider.GetRequiredService<ScopeProbe>()));
	}
}

internal sealed class CatalogRegistration : IServiceRegistration
{
	public void Register(IServiceCollection services, IConfiguration configuration)
	{
		services.TryAddScoped<ScopeProbe>();
		services.TryAddScoped<SampleDependencies>();
		services.TryAddScoped<IReportRepository>(static provider =>
		{
			var probe = provider.GetRequiredService<ScopeProbe>();
			probe.ObserveRead();
			return new ReportRepository(provider.GetRequiredService<IDataAccessor>(), string.Empty, "compiler");
		});
	}
}
#endregion

#region 运行与构建
// 仅供观察作用域。正式 Runner 的公共方法不传递编译结果。
public interface IReportRunner
{
	ValueTask VerifyAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default);
}

public sealed class ReportRunner : IReportRunner
{
	internal ReportRunner(ReportPlanProvider plans, ScopeProbe request)
	{
		this.Provider = plans;
		this.Request = request;
	}

	internal ReportPlanProvider Provider { get; }
	internal ScopeProbe Request { get; }
	internal ReportPlanProvider.Result? Result { get; private set; }

	public async ValueTask VerifyAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		ObjectDisposedException.ThrowIf(this.Request.Disposed, this);
		this.Result = await this.Provider.GetPlanAsync(workspaceId, reportId, cancellation);
		ObjectDisposedException.ThrowIf(this.Request.Disposed, this);
	}
}

internal sealed class SampleDependencies(ScopeProbe probe)
{
	internal async ValueTask<ReportManifest.Dependency> ResolveAsync(CancellationToken cancellation)
	{
		await probe.ObserveBuildAsync(cancellation);
		var key = new ReportManifest.Key(ReportManifest.Kind.Query, "S42");
		return new(key, Zongsoft.Common.Checksum.Compute("SHA256", "approved-store-sales"u8));
	}
}
#endregion

#region 作用域观测
internal sealed class ScopeLog
{
	internal static readonly AsyncLocal<string?> Actor = new();
	internal int Created;
	internal int Disposed;
	internal int Builds;
	internal int Reads;
	internal int RepeatedDisposals;
	internal Func<CancellationToken, Task>? Building;
	internal Func<Task>? Releasing;
	internal Action? Verified;
	internal ScopeProbe? Builder;
}

internal sealed class ScopeProbe(ScopeLog log) : IAsyncDisposable
{
	#region 实验观测
	private bool _reader;
	private bool _builder;
	internal bool Disposed { get; private set; }
	internal int Id { get; } = Interlocked.Increment(ref log.Created);

	internal void ObserveRead()
	{
		if(ScopeLog.Actor.Value != null || Transaction.Current != null || this.Disposed || _reader)
			throw new InvalidOperationException();

		_reader = true;
		Interlocked.Increment(ref log.Reads);
	}

	internal async ValueTask ObserveBuildAsync(CancellationToken cancellation)
	{
		if(!_reader || this.Disposed || _builder || ScopeLog.Actor.Value != null || Transaction.Current != null)
			throw new InvalidOperationException();

		_builder = true;
		log.Builder = this;
		Interlocked.Increment(ref log.Builds);

		if(log.Building is { } gate)
			await gate(cancellation);

		ObjectDisposedException.ThrowIf(this.Disposed, this);
	}
	#endregion

	#region 释放资源
	public async ValueTask DisposeAsync()
	{
		if(this.Disposed)
		{
			Interlocked.Increment(ref log.RepeatedDisposals);
			return;
		}

		try
		{
			if(_builder && log.Releasing is { } gate)
				await gate();
		}
		finally
		{
			this.Disposed = true;
			Interlocked.Increment(ref log.Disposed);

			if(_reader && !_builder)
				log.Verified?.Invoke();
		}
	}
	#endregion
}
#endregion
