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
using System.Collections.Generic;

using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Common;
using Zongsoft.Caching;
using Zongsoft.Reporting;
using Zongsoft.Reporting.Definitions;

// 第 80 稿作用域实验。使用第 78 稿的批次规则，保留一个受信目录和一种固定的共享查询。
internal sealed class ReportPlanProvider(IServiceScopeFactory scopes) : IAsyncDisposable
{
	#region 私有字段
	private readonly Lock _sync = new();
	private readonly MemoryCache _retained = new();
	private readonly Dictionary<Key, Batch> _reads = [];
	private readonly Dictionary<Key, Build> _builds = [];
	private readonly HashSet<Task<Result?>> _active = [];
	private readonly SemaphoreSlim _permits = new(4);
	private readonly CancellationTokenSource _stopping = new();
	private TaskCompletionSource? _stopped;
	#endregion

	#region 获取计划
	internal ValueTask<Result?> GetPlanAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		var key = new Key(workspaceId, reportId);
		Task<Result?> task;

		lock(_sync)
		{
			ObjectDisposedException.ThrowIf(_stopped != null, this);

			if(_reads.TryGetValue(key, out var current) && !current.Started)
				task = current.Task;
			else
			{
				if(_active.Count >= 64)
					throw new OperationException("ReportBusy", null);

				var batch = new Batch();
				var turn = current?.Selected.Task ?? Task.CompletedTask;
				_reads[key] = batch;

				// 只在同步派发期间阻断环境上下文的传播。编译作用域在工作任务内部创建。
				using(ExecutionContext.SuppressFlow())
				{
					task = batch.Task = Task.Run(() => this.ResolveAsync(key, batch, turn));
					_active.Add(task);
					_ = task.ContinueWith(this.Observe, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
				}
			}
		}

		return new(cancellation.CanBeCanceled ? task.WaitAsync(cancellation) : task);
	}

	private void Observe(Task<Result?> task)
	{
		_ = task.Exception;

		lock(_sync)
			_active.Remove(task);
	}
	#endregion

	#region 发布选择与交付
	private async Task<Result?> ResolveAsync(Key key, Batch batch, Task turn)
	{
		await turn;
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
		timeout.CancelAfter(TimeSpan.FromSeconds(30));
		var cancellation = timeout.Token;
		Build? owner = null;
		bool selected = false;

		try
		{
			Entry? existing = null;
			Build? pending = null;
			Result? created = null;
			cancellation.ThrowIfCancellationRequested();

			await using(var scope = scopes.CreateAsyncScope())
			{
				var repository = scope.ServiceProvider.GetRequiredService<IReportRepository>();

				lock(_sync)
				{
					batch.Started = true;
					_retained.TryGetValue(key, out existing);
					_builds.TryGetValue(key, out pending);
				}

				var candidate = existing?.Result.Manifest ?? pending?.Manifest;
				var format = existing?.Format ?? pending?.Format;
				var (matched, descriptor) = await SelectAsync(repository, key, candidate, format, cancellation);

				if(!matched && descriptor == null)
				{
					lock(_sync)
					{
						_retained.Remove(key);
						_builds.Remove(key);
					}

					return null;
				}

				if(descriptor != null)
				{
					owner = new Build(descriptor.Manifest, descriptor.Type, batch.Task);

					lock(_sync)
					{
						_retained.Remove(key);
						_builds[key] = owner;
					}
				}

				this.ReleaseRead(key, batch);
				selected = true;

				if(owner != null)
				{
					await _permits.WaitAsync(cancellation);

					try
					{
						var dependencies = scope.ServiceProvider.GetRequiredService<SampleDependencies>();
						created = await CompileAsync(descriptor!, dependencies, cancellation);
					}
					finally
					{
						_permits.Release();
					}
				}
			}

			// 命中、跟随和写回都在本批异步释放成功后执行。清理失败不能产生成功条目。
			cancellation.ThrowIfCancellationRequested();

			if(owner == null)
				return existing?.Result ?? await pending!.Task.WaitAsync(cancellation);

			lock(_sync)
			{
				if(_stopped != null)
					throw new OperationCanceledException(cancellation);

				if(_builds.GetValueOrDefault(key) != owner)
					throw new OperationException("ReportPublicationChanged", null);

				if(_retained.Count < 16)
					_retained.SetValue(key, new Entry(created!, owner.Format), new MemoryCache.Expiration(TimeSpan.FromMinutes(5)));

				_builds.Remove(key);
			}

			return created;
		}
		catch(InvalidDataException) when(!selected)
		{
			lock(_sync)
			{
				_retained.Remove(key);
				_builds.Remove(key);
			}

			throw;
		}
		finally
		{
			if(!selected)
				this.ReleaseRead(key, batch);

			if(owner != null)
			{
				lock(_sync)
				{
					if(_builds.GetValueOrDefault(key) == owner)
						_builds.Remove(key);
				}
			}
		}
	}

	private void ReleaseRead(Key key, Batch batch)
	{
		lock(_sync)
		{
			if(_reads.GetValueOrDefault(key) == batch)
				_reads.Remove(key);

			batch.Selected.TrySetResult();
		}
	}

	private static async ValueTask<(bool Matched, IReportRepository.IPublication? Descriptor)> SelectAsync(
		IReportRepository repository, Key key, ReportManifest? candidate, string? format, CancellationToken cancellation)
	{
		// 夹具为可信写入目录，显式选择快速核验。其他仓储走完整清单。
		var verifier = candidate == null ? null : repository as IReportRepository.IPublicationVerifier;

		if(verifier != null && await verifier.IsCurrentAsync(candidate!, format!, cancellation))
			return (true, null);

		var descriptor = await repository.GetPublicationAsync(key.WorkspaceId, key.ReportId, cancellation);

		if(descriptor == null)
			return (false, null);

		var manifest = descriptor.Manifest;

		if(manifest.WorkspaceId != key.WorkspaceId || manifest.ReportId != key.ReportId || manifest.EngineVersion != "E1" ||
			manifest.PublicationVersion < candidate?.PublicationVersion)
			throw new InvalidDataException();

		if(manifest.PublicationVersion != candidate?.PublicationVersion)
			return (false, descriptor);

		if(verifier != null || descriptor.Type != format || manifest.DefinitionDigest != candidate.DefinitionDigest ||
			manifest.DependencyDigest != candidate.DependencyDigest || manifest.EngineVersion != candidate.EngineVersion)
			throw new InvalidDataException();

		return (true, null);
	}
	#endregion

	#region 样例构建
	private static async Task<Result> CompileAsync(IReportRepository.IPublication publication, SampleDependencies dependencies, CancellationToken cancellation)
	{
		var manifest = publication.Manifest;
		var read = await ReportDefinitionReader.ReadAsync(publication, cancellation);

		if(read.Definition?.Datasets.Count != 1 || read.Format != ReportDefinitionFormat.Xml || publication.Type != "rptx")
			throw new InvalidDataException();

		var dataset = read.Definition.Datasets[0];

		if(dataset.Binding is not DatasetBinding.Shared { Reference: "catalog/store-sales", Revision: 3 })
			throw new InvalidDataException();

		var target = await dependencies.ResolveAsync(cancellation);
		_ = ReportManifest.Restore(manifest.WorkspaceId, manifest.ReportId, manifest.PublicationVersion, manifest.EngineVersion,
			manifest.DefinitionDigest, manifest.DependencyDigest, [target], [new([dataset.Name], target.Identity)]);
		return new Result(manifest, new ReportPlan(read.Definition, dataset.Name));
	}
	#endregion

	#region 有序关闭
	public ValueTask DisposeAsync()
	{
		TaskCompletionSource stopped;
		Task[] tasks;

		lock(_sync)
		{
			if(_stopped != null)
				return new(_stopped.Task);

			_stopped = stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
			tasks = _active.Cast<Task>().ToArray();
		}

		_ = this.DrainAsync(tasks, stopped);
		return new(stopped.Task);
	}

	private async Task DrainAsync(Task[] tasks, TaskCompletionSource stopped)
	{
		try
		{
			try
			{
				await _stopping.CancelAsync();
			}
			finally
			{
				await Task.WhenAll(tasks).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
				_permits.Dispose();
				_retained.Dispose();
				_stopping.Dispose();
			}

			stopped.TrySetResult();
		}
		catch(Exception error)
		{
			stopped.TrySetException(error);
		}
	}
	#endregion

	#region 嵌套类型
	internal sealed class Result(ReportManifest manifest, ReportPlan plan)
	{
		public ReportManifest Manifest { get; } = manifest;
		public ReportPlan Plan { get; } = plan;
	}

	private sealed class Entry(Result result, string format)
	{
		public Result Result { get; } = result;
		public string Format { get; } = format;
	}

	private sealed class Build(ReportManifest manifest, string format, Task<Result?> task)
	{
		public ReportManifest Manifest { get; } = manifest;
		public string Format { get; } = format;
		public Task<Result?> Task { get; } = task;
	}

	private sealed class Batch
	{
		public bool Started;
		public Task<Result?> Task = null!;
		public readonly TaskCompletionSource Selected = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	private readonly struct Key(Guid workspaceId, string reportId) : IEquatable<Key>
	{
		public Guid WorkspaceId { get; } = workspaceId;
		public string ReportId { get; } = reportId;
		public bool Equals(Key other) => this.WorkspaceId == other.WorkspaceId && this.ReportId == other.ReportId;
		public override bool Equals(object? obj) => obj is Key other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.ReportId);
		public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}";
	}
	#endregion
}

// 用真实不可变定义和一个数据集名称代替尚未实现的编译计划。
internal sealed class ReportPlan(ReportDefinition definition, string dataset)
{
	#region 公共属性
	public ReportDefinition Definition { get; } = definition;
	public string Dataset { get; } = dataset;
	#endregion
}
