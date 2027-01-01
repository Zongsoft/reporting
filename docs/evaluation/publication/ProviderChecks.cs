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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Services;
using Zongsoft.Data;
using Zongsoft.Data.Transactions;
using Zongsoft.Reporting;

using static ReportPublisher;

internal static class ProviderChecks
{
	#region 真实容器与评审目录
	private const string REPORT = "sales";
	private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

	public static async Task RunAsync(IDataAccessor data, IReportRepository writer, ReadTrace trace)
	{
		var workspace = Guid.NewGuid();
		var file = new FileReportDescriptor(Path.GetFullPath("core/test/Definitions/Examples/stores.rptx"));
		await writer.SaveAsync(workspace, REPORT, 0, file);
		await PublishAsync(writer, workspace);
		trace.Statements.Clear();

		var services = new ServiceCollection();
		var log = new ScopeLog();
		services.AddSingleton(log);
		services.AddSingleton(data);
		var configuration = new ConfigurationBuilder().Build();
		services.Register(typeof(RuntimeRegistration).Assembly, configuration);
		services.Register(typeof(RuntimeRegistration).Assembly, configuration);
		Ensure(services.Count(item => item.ServiceType == typeof(ReportPlanProvider) && item.Lifetime == ServiceLifetime.Singleton) == 1);
		Ensure(services.Count(item => item.ServiceType == typeof(IReportRunner) && item.Lifetime == ServiceLifetime.Scoped) == 1);
		Ensure(services.Count(item => item.ServiceType == typeof(IReportRepository) && item.Lifetime == ServiceLifetime.Scoped) == 1);

		var factory = new Zongsoft.Services.ServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		var root = factory.CreateServiceProvider(factory.CreateBuilder(services));

		await using(var owner = (IAsyncDisposable)root)
		{
			await RejectAsync<InvalidOperationException>(() => Task.FromResult(root.GetRequiredService<IReportRunner>()));
			await RejectAsync<InvalidOperationException>(() => Task.FromResult(root.GetRequiredService<IReportRepository>()));
			var provider = root.GetRequiredService<ReportPlanProvider>();
			Ensure(log.Created == 0);
			Console.WriteLine("PASS internal registration twice, one provider, scoped runner and repository, invalid root resolution blocked");
			var result = await VerifyScopesAsync(root, log, workspace, trace);
			Measure(result);
			await VerifyOtherHostAsync(data, workspace, result, provider);
			Ensure(await provider.GetPlanAsync(Guid.NewGuid(), REPORT) == null);
			await PublishAsync(writer, workspace);
			await VerifyCleanupAsync(provider, log, workspace);
			await PublishAsync(writer, workspace);
			await VerifyShutdownAsync(provider, log, workspace);
		}

		Ensure(log.Created == log.Disposed && log.RepeatedDisposals == 0);
		Console.WriteLine($"PASS shutdown, scopes={log.Created}, disposed={log.Disposed}, duplicates={log.RepeatedDisposals}");
	}

	private static async Task VerifyOtherHostAsync(IDataAccessor data, Guid workspace, ReportPlanProvider.Result earlier, ReportPlanProvider first)
	{
		var log = new ScopeLog();
		var services = new ServiceCollection();
		services.AddSingleton(log);
		services.AddSingleton(data);
		services.Register(typeof(RuntimeRegistration).Assembly, new ConfigurationBuilder().Build());
		var factory = new Zongsoft.Services.ServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		var host = factory.CreateServiceProvider(factory.CreateBuilder(services));
		ReportPlanProvider second;

		await using(var owner = (IAsyncDisposable)host)
		{
			second = host.GetRequiredService<ReportPlanProvider>();
			Ensure(!ReferenceEquals(first, second));
			var result = await second.GetPlanAsync(workspace, REPORT);
			Ensure(result != null && !ReferenceEquals(result, earlier) && result.Manifest.PublicationVersion == earlier.Manifest.PublicationVersion);
			Ensure(log.Builds == 1 && log.Created == log.Disposed);
		}

		await RejectAsync<ObjectDisposedException>(() => second.GetPlanAsync(workspace, REPORT).AsTask());
		Ensure(ReferenceEquals(earlier, await first.GetPlanAsync(workspace, REPORT)));
		Console.WriteLine("PASS separate roots reuse neither plan nor provider, DI disposed the second provider");
	}

	private static async Task PublishAsync(IReportRepository writer, Guid workspace)
	{
		var draft = await writer.GetDraftAsync(workspace, REPORT) ?? throw new InvalidDataException();
		var change = await Change.PrepareAsync(writer, new Request(draft.State, Guid.NewGuid()));
		await writer.CommitAsync(change);
	}
	#endregion

	#region 作用域交错
	private static async Task<ReportPlanProvider.Result> VerifyScopesAsync(IServiceProvider root, ScopeLog log, Guid workspace, ReadTrace trace)
	{
		var entered = Gate();
		var resume = Gate();
		var joined = Gate();
		log.Building = token =>
		{
			entered.TrySetResult();
			return resume.Task.WaitAsync(token);
		};
		log.Verified = () => joined.TrySetResult();
		await using var second = root.CreateAsyncScope();
		var other = (ReportRunner)second.ServiceProvider.GetRequiredService<IReportRunner>();
		ReportRunner first;
		ScopeLog.Actor.Value = "request";

		await using(var transaction = new Transaction())
		{
			await using var scope = root.CreateAsyncScope();
			first = (ReportRunner)scope.ServiceProvider.GetRequiredService<IReportRunner>();
			Ensure(first == scope.ServiceProvider.GetRequiredService<IReportRunner>());
			Ensure(!ReferenceEquals(first, other) && ReferenceEquals(first.Provider, other.Provider));
			Ensure(first.Request.Id != other.Request.Id && Transaction.Current != null);

			// 单独创建依赖注入作用域不会自动切断异步环境中的主体或事务。
			await using(var nested = root.CreateAsyncScope())
			{
				Ensure(ScopeLog.Actor.Value == "request" && Transaction.Current != null);
				await RejectAsync<InvalidOperationException>(() => Task.FromResult(nested.ServiceProvider.GetRequiredService<IReportRepository>()));
			}

			Ensure(log.Disposed == 1);

			using var cancellation = new CancellationTokenSource();
			var caller = first.VerifyAsync(workspace, REPORT, cancellation.Token).AsTask();
			await entered.Task.WaitAsync(_limit);
			Ensure(log.Builder != null && log.Builder.Id != first.Request.Id && log.Builder.Id != other.Request.Id);
			cancellation.Cancel();
			await RejectAsync<OperationCanceledException>(() => caller);
			Ensure(Transaction.Current != null && ScopeLog.Actor.Value == "request");
		}

		ScopeLog.Actor.Value = null;
		Ensure(Transaction.Current == null && first.Request.Disposed && log.Builder?.Disposed == false);
		var follower = other.VerifyAsync(workspace, REPORT).AsTask();
		await joined.Task.WaitAsync(_limit);
		Ensure(!follower.IsCompleted && log.Disposed == 3 && log.Builds == 1);
		resume.SetResult();
		await follower.WaitAsync(_limit);
		var result = other.Result ?? throw new InvalidDataException();
		Ensure(log.Builder!.Disposed && result.Plan.Dataset == "sales" && result.Manifest.PublicationVersion == 1);
		Ensure(log.Reads == 2 && log.Builds == 1 && trace.Statements.Count == 3);
		Console.WriteLine("PASS different runners, independent scope, no ambient actor/transaction, canceled caller disposed, follower joined");
		log.Building = null;
		log.Verified = null;
		await other.VerifyAsync(workspace, REPORT);
		Ensure(ReferenceEquals(other.Result, result) && log.Builds == 1 && trace.Statements.Count == 4);
		Console.WriteLine("PASS hot result reused, only one extra header, no scoped dependency retained by the sample plan");
		return result;
	}

	private static async Task VerifyCleanupAsync(ReportPlanProvider provider, ScopeLog log, Guid workspace)
	{
		var disposing = Gate();
		var release = Gate();
		var joined = Gate();
		log.Verified = () => joined.TrySetResult();
		log.Releasing = async () =>
		{
			disposing.TrySetResult();
			await release.Task.WaitAsync(_limit);
			throw new IOException();
		};
		var count = log.Builds;
		var owner = provider.GetPlanAsync(workspace, REPORT).AsTask();
		await disposing.Task.WaitAsync(_limit);
		var follower = provider.GetPlanAsync(workspace, REPORT).AsTask();
		await joined.Task.WaitAsync(_limit);
		Ensure(!owner.IsCompleted && !follower.IsCompleted && log.Builds == count + 1);
		release.SetResult();
		await RejectAsync<IOException>(() => owner);
		await RejectAsync<IOException>(() => follower);
		log.Releasing = null;
		log.Verified = null;
		var result = await provider.GetPlanAsync(workspace, REPORT);
		Ensure(result?.Manifest.PublicationVersion == 2 && log.Builds == count + 2);
		Console.WriteLine("PASS asynchronous cleanup failure reached both waiters, no cache insertion, retry succeeded");
	}

	private static async Task VerifyShutdownAsync(ReportPlanProvider provider, ScopeLog log, Guid workspace)
	{
		var started = Gate();
		var disposing = Gate();
		var finish = Gate();
		log.Building = token =>
		{
			started.TrySetResult();
			return Task.Delay(Timeout.InfiniteTimeSpan, token);
		};
		log.Releasing = () =>
		{
			disposing.TrySetResult();
			return finish.Task.WaitAsync(_limit);
		};
		var pending = provider.GetPlanAsync(workspace, REPORT).AsTask();
		await started.Task.WaitAsync(_limit);
		var first = provider.DisposeAsync().AsTask();
		await disposing.Task.WaitAsync(_limit);
		var second = provider.DisposeAsync().AsTask();
		Ensure(!first.IsCompleted && !second.IsCompleted);
		await RejectAsync<ObjectDisposedException>(() => provider.GetPlanAsync(workspace, REPORT).AsTask());
		finish.SetResult();
		await Task.WhenAll(first, second).WaitAsync(_limit);
		await RejectAsync<OperationCanceledException>(() => pending);
		Ensure(log.Builder!.Disposed);
		Console.WriteLine("PASS concurrent stop waits for scope disposal and refuses new work");
	}
	#endregion

	#region 结果载体对照
	private static void Measure(ReportPlanProvider.Result result)
	{
		const int COUNT = 8192;
		var references = new ReportPlanProvider.Result[COUNT];
		var tuples = new (ReportManifest, ReportPlan)?[COUNT];
		var values = new Pair?[COUNT];
		var sizes = new long[5];

		for(int n = -1; n < sizes.Length; n++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();

			for(int i = 0; i < COUNT; i++)
				references[i] = new(result.Manifest, result.Plan);

			if(n >= 0)
				sizes[n] = (GC.GetAllocatedBytesForCurrentThread() - before) / COUNT;
		}

		Array.Sort(sizes);
		var baseline = GC.GetAllocatedBytesForCurrentThread();

		for(int i = 0; i < COUNT; i++)
		{
			references[i] = result;
			tuples[i] = (result.Manifest, result.Plan);
			values[i] = new Pair(result.Manifest, result.Plan);
		}

		var reused = GC.GetAllocatedBytesForCurrentThread() - baseline;
		GC.KeepAlive(references);
		GC.KeepAlive(tuples);
		GC.KeepAlive(values);
		Console.WriteLine($"Result B/new={sizes[2]}, assignment B/all={reused}, slots={Unsafe.SizeOf<ReportPlanProvider.Result?>()}/{Unsafe.SizeOf<(ReportManifest, ReportPlan)?>()}/{Unsafe.SizeOf<Pair?>()}");
		Console.WriteLine($"ValueTask<T> B: reference={Unsafe.SizeOf<ValueTask<ReportPlanProvider.Result?>>()}, tuple={Unsafe.SizeOf<ValueTask<(ReportManifest, ReportPlan)?>>()}, struct={Unsafe.SizeOf<ValueTask<Pair?>>()}");
	}

	private readonly struct Pair(ReportManifest manifest, ReportPlan plan)
	{
		public ReportManifest Manifest { get; } = manifest;
		public ReportPlan Plan { get; } = plan;
	}
	#endregion

	#region 断言
	private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

	private static async Task RejectAsync<T>(Func<Task> callback) where T : Exception
	{
		try
		{
			await callback().WaitAsync(_limit);
		}
		catch(T)
		{
			return;
		}

		throw new InvalidOperationException();
	}

	private static void Ensure(bool value)
	{
		if(!value)
			throw new InvalidOperationException();
	}
	#endregion
}
