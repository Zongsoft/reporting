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

#:project ../../core/src/Zongsoft.Reporting.csproj
#:package Zongsoft.Plugins

using System.Diagnostics;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Reporting;
using Zongsoft.Reporting.Definitions;

// 在独立进程中运行。默认使用仓库样例和临时生成的压力样例，也可传入一个只读模板目录。
if(args.Length > 1)
{
	Console.Error.WriteLine("Expected a single template directory.");
	return 2;
}

var root = Directory.CreateTempSubdirectory("report-definition-");

try
{
	root.CreateSubdirectory("plugins");
	using var host = await Zongsoft.Plugins.Hosting.Application.DaemonAsync("Reporting.Measurements", [$"contentRoot={root.FullName}"], builder =>
	{
		builder.Logging.ClearProviders();
		builder.Services.AddScoped<DefinitionLoader>();
	});

	await host.StartAsync();

	try
	{
		var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
		var token = lifetime.ApplicationStopping;
		var workload = new Workload(host.Services);
		var samples = args.Length == 0 ?
			await Samples.CreateAsync(root.FullName, token) :
			Samples.FromDirectory(args[0]);

		if(samples.Count == 0)
		{
			Console.Error.WriteLine("No .rptj or .rptx files.");
			return 2;
		}

		Console.WriteLine($"runtime={Environment.Version} cpu={Environment.ProcessorCount} serverGC={System.Runtime.GCSettings.IsServerGC} files={samples.Count}");
		Console.WriteLine("case,input_B,workers,max_active,reads,wall_ms,p50_ms,p95_ms,allocated_B_per_read");

		foreach(var (name, file) in samples)
			await workload.MeasureAsync(name, file, token);

		using var process = Process.GetCurrentProcess();
		Console.WriteLine($"process_peak_working_set_B={process.PeakWorkingSet64}");
	}
	finally
	{
		await host.StopAsync();
	}
}
finally
{
	// 只回收本次新建的临时宿主目录。调用者提供的输入目录始终独立。
	root.Delete(true);
}

return 0;

internal sealed class DefinitionLoader(IHostApplicationLifetime lifetime)
{
	#region 公共方法
	public async ValueTask<ReportDefinitionReader.Result> ReadAsync(IReportDescriptor descriptor)
	{
		var result = await ReportDefinitionReader.ReadAsync(descriptor, lifetime.ApplicationStopping);

		if(!result.Succeeded)
			throw new InvalidDataException(result.Diagnostics[0].Code);

		return result;
	}
	#endregion
}

internal static class Samples
{
	#region 公共方法
	public static List<(string Name, string File)> FromDirectory(string directory)
	{
		var files = new List<(string, string)>();

		foreach(var path in Directory.EnumerateFiles(Path.GetFullPath(directory)).Order(StringComparer.Ordinal))
		{
			var extension = Path.GetExtension(path);

			if(extension.Equals(".rptj", StringComparison.OrdinalIgnoreCase) || extension.Equals(".rptx", StringComparison.OrdinalIgnoreCase))
				files.Add(($"sample{files.Count + 1}{extension}", path));
		}

		return files;
	}

	public static async Task<List<(string Name, string File)>> CreateAsync(string root, CancellationToken cancellation)
	{
		var files = new List<(string, string)>();
		var examples = Path.GetFullPath("core/test/Definitions/Examples");

		foreach(var format in new[] { ReportDefinitionFormat.Json, ReportDefinitionFormat.Xml })
		{
			foreach(var name in new[] { "snapshotView", "stores" })
			{
				var file = name + format.Extension;
				files.Add((file, Path.Combine(examples, file)));
			}

			var dense = ReportDefinition.CreateBuilder("lines", "Lines", "en-US", ReportDefinition.CurrentVersion);

			for(int section = 0; section < 2; section++)
			{
				var items = Enumerable.Range(0, 1024).Select(i =>
					new ComponentDefinition.Line($"line{section}_{i}", new(0, i * 10, 900, 1), "#000000"));
				dense.Sections.Add(new($"page{section}", new(1000, 12000), new(11000, items)));
			}

			var densePath = Path.Combine(root, "dense" + format.Extension);
			await SaveAsync(densePath, dense.Build(), format, cancellation);
			files.Add((Path.GetFileName(densePath), densePath));

			// 首先按非空值测量格式开销，保留 XML 结束标签和文档末尾的 LF。
			var builder = ReportDefinition.CreateBuilder("longText", "Long text", "en-US", ReportDefinition.CurrentVersion);
			builder.Sections.Add(new("page", new(1000, 1000), new(100, [new ComponentDefinition.Line("line", new(0, 0, 900, 1), "#000000")])));

			for(int i = 0; i < 16; i++)
				builder.Extensions.Add(new("urn:test", $"item{i}", 1, false, "x"));

			const int LIMIT = 1024 * 1024;
			var path = Path.Combine(root, "limit" + format.Extension);
			int available = LIMIT - (int)await SaveAsync(path, builder.Build(), format, cancellation) + 16;

			for(int i = 0; i < 16; i++)
				builder.Extensions[i] = new("urn:test", $"item{i}", 1, false, new string('x', available / 16 + (i < available % 16 ? 1 : 0)));

			if(await SaveAsync(path, builder.Build(), format, cancellation) != LIMIT)
				throw new InvalidDataException();

			files.Add((Path.GetFileName(path), path));
		}

		return files;
	}
	#endregion

	#region 私有方法
	private static async Task<long> SaveAsync(string path, ReportDefinition definition, ReportDefinitionFormat format, CancellationToken cancellation)
	{
		await using var output = File.Create(path);
		var result = await ReportDefinitionWriter.WriteAsync(output, definition, format, cancellation);
		return result.Succeeded ? result.BytesWritten : throw new InvalidDataException(result.Diagnostics[0].Code);
	}
	#endregion
}

internal sealed class Workload(IServiceProvider services)
{
	#region 私有变量
	private int _active;
	private int _maximum;
	private long _validationBytes;
	#endregion

	#region 公共方法
	public async Task MeasureAsync(string name, string path, CancellationToken cancellation)
	{
		var descriptor = new FileReportDescriptor(path);
		long size = new FileInfo(path).Length;
		const int READS = 64;

		foreach(int workers in new[] { 1, 4, 16 })
		{
			var ticks = new long[READS];
			await this.BatchAsync(descriptor, workers, ticks, 0);
			_maximum = 0;
			long allocated = GC.GetTotalAllocatedBytes(true);
			long start = Stopwatch.GetTimestamp();

			for(int offset = 0; offset < READS; offset += workers)
			{
				cancellation.ThrowIfCancellationRequested();
				await this.BatchAsync(descriptor, workers, ticks, offset);
			}

			var elapsed = Stopwatch.GetElapsedTime(start);
			long bytes = GC.GetTotalAllocatedBytes(true) - allocated;
			Array.Sort(ticks);
			double p50 = ticks[READS / 2 - 1] * 1000d / Stopwatch.Frequency;
			double p95 = ticks[(int)Math.Ceiling(READS * 0.95) - 1] * 1000d / Stopwatch.Frequency;
			Console.WriteLine(FormattableString.Invariant($"{name},{size},{workers},{_maximum},{READS},{elapsed.TotalMilliseconds:F2},{p50:F3},{p95:F3},{bytes / READS}"));
		}

		// 另测读取完成后至语义校验结束的持有时间，不把校验分配计入读文件的成本。
		const int CONCURRENCY = 16;
		var holding = new long[READS];
		await this.BatchAsync(descriptor, CONCURRENCY, holding, 0, true);
		_maximum = 0;
		_validationBytes = 0;

		for(int offset = 0; offset < READS; offset += CONCURRENCY)
		{
			cancellation.ThrowIfCancellationRequested();
			await this.BatchAsync(descriptor, CONCURRENCY, holding, offset, true);
		}

		Array.Sort(holding);
		double duration = holding[(int)Math.Ceiling(READS * 0.95) - 1] * 1000000d / Stopwatch.Frequency;
		Console.WriteLine(FormattableString.Invariant($"validated,{name},workers={CONCURRENCY},max_held={_maximum},p95_us={duration:F2},allocated_B_per_validation={_validationBytes / READS}"));

		// 保留量另行测量，不在计时区间做强制回收。
		await this.RetentionAsync(name, descriptor);
	}
	#endregion

	#region 并发读取
	private async Task BatchAsync(IReportDescriptor descriptor, int workers, long[] ticks, int offset, bool measureHold = false)
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var tasks = new Task[workers];

		for(int i = 0; i < workers; i++)
			tasks[i] = this.ReadAsync(descriptor, gate.Task, ticks, offset + i, measureHold);

		gate.SetResult();
		await Task.WhenAll(tasks);
	}

	private async Task ReadAsync(IReportDescriptor descriptor, Task ready, long[] ticks, int index, bool measureHold)
	{
		await ready;
		long start = measureHold ? 0 : this.Begin();

		try
		{
			await using var scope = services.CreateAsyncScope();
			var loader = scope.ServiceProvider.GetRequiredService<DefinitionLoader>();
			var result = await loader.ReadAsync(descriptor);

			if(measureHold)
			{
				long acquired = this.Begin();
				long before = GC.GetAllocatedBytesForCurrentThread();

				try
				{
					foreach(var diagnostic in ReportDefinitionValidator.Validate(result.Definition!))
						result.TryGetLocation(diagnostic.Path, out _);

					GC.KeepAlive(result);
				}
				finally
				{
					long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
					ticks[index] = this.End(acquired);
					Interlocked.Add(ref _validationBytes, bytes);
				}
			}
		}
		finally
		{
			if(!measureHold)
				ticks[index] = this.End(start);
		}
	}

	private long Begin()
	{
		long start = Stopwatch.GetTimestamp();
		int active = Interlocked.Increment(ref _active);
		int previous = Volatile.Read(ref _maximum);

		while(previous < active && Interlocked.CompareExchange(ref _maximum, active, previous) != previous)
			previous = Volatile.Read(ref _maximum);

		return start;
	}

	private long End(long start)
	{
		Interlocked.Decrement(ref _active);
		return Stopwatch.GetTimestamp() - start;
	}
	#endregion

	#region 保留量测量
	private async Task RetentionAsync(string name, IReportDescriptor descriptor)
	{
		const int COPIES = 16;
		var results = new ReportDefinitionReader.Result[COPIES];
		var models = new ReportDefinition[COPIES];

		var resultRefs = new WeakReference[COPIES];
		var modelRefs = new WeakReference[COPIES];
		await this.FillAsync(descriptor, results, resultRefs, modelRefs);

		// 先退出最后一次文件读取的延续，避免测量栈帧自己持有最后一个结果。
		await Task.Yield();
		long full = GC.GetTotalMemory(true);
		KeepModels(results, models);
		long definitions = GC.GetTotalMemory(true);

		for(int i = 0; i < COPIES; i++)
		{
			if(resultRefs[i].IsAlive || !modelRefs[i].IsAlive)
				throw new InvalidOperationException();
		}

		Array.Clear(models);
		long released = GC.GetTotalMemory(true);

		if(resultRefs.Any(item => item.IsAlive) || modelRefs.Any(item => item.IsAlive))
			throw new InvalidOperationException();

		Console.WriteLine($"retained,{name},{COPIES},result_B={full - released},definition_B={definitions - released},difference_B={full - definitions}");
		GC.KeepAlive(results);
		GC.KeepAlive(models);
	}

	private async Task FillAsync(IReportDescriptor descriptor, ReportDefinitionReader.Result[] results, WeakReference[] resultRefs, WeakReference[] modelRefs)
	{
		for(int i = 0; i < results.Length; i++)
		{
			await using var scope = services.CreateAsyncScope();
			results[i] = await scope.ServiceProvider.GetRequiredService<DefinitionLoader>().ReadAsync(descriptor);
			resultRefs[i] = new WeakReference(results[i]);
			modelRefs[i] = new WeakReference(results[i].Definition);
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void KeepModels(ReportDefinitionReader.Result[] results, ReportDefinition[] models)
	{
		for(int i = 0; i < results.Length; i++)
			models[i] = results[i].Definition!;

		Array.Clear(results);
	}
	#endregion
}
