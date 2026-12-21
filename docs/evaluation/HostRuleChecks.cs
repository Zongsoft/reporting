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
#:property PublishAot=false

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Immutable;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Services;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime;

// 使用真实服务注册、作用域和第一段报表绑定。后半段只模拟门店目标，不连接业务来源。
var services = new ServiceCollection();
services.Register(typeof(Registration).Assembly, new ConfigurationBuilder().Build());
await using var root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
using var file = File.OpenRead("docs/evaluation/http/targets-shared.rptj");
var loaded = await ReportDefinitionReader.ReadAsync(file);
var report = loaded.Definition ?? throw new InvalidOperationException();
var dataset = report.Datasets["targets"];
var descriptor = new QueryDescriptor([new("day", FieldType.Date, false)], dataset.Schema);
var day = new DateOnly(2026, 12, 16);
var first = Bind(day);
var second = Bind(day.AddDays(1));
var rule = new HostRule("salesRegion", 4, new("region", FieldType.String, false, length: 32));
var entry = new Entry("S42", descriptor, rule);
var twin = new Entry("S42", descriptor, rule);
var alternate = new Entry("S43", descriptor, rule);
var registration = root.ResolveAll<Registration.Item>().Single();
var catalog = new Catalog([registration]);
Expect<InvalidOperationException>(() => new Catalog([registration, registration]));
Expect<KeyNotFoundException>(() => catalog.Find(entry, new HostRule("SalesRegion", 4, rule.Output)));
Expect<KeyNotFoundException>(() => catalog.Find(entry, new HostRule(rule.Key, 5, rule.Output)));
Expect<KeyNotFoundException>(() => catalog.Find(entry, new HostRule(rule.Key, 4, new("currency", FieldType.String, false, length: 32))));
Expect<KeyNotFoundException>(() => catalog.Find(alternate, rule));
Expect<InvalidOperationException>(() => root.ResolveRequired<Business>());
Console.WriteLine("PASS registration, duplicate, exact key, revision, target, approval and root scope rejection");

// 同一请求借用已有作用域。改变业务服务返回值，已准备实参仍然保持不变。
Business borrowed;

await using(var scope = root.CreateAsyncScope())
{
	var provider = scope.ServiceProvider;
	borrowed = provider.ResolveRequired<Business>();
	Ensure(ReferenceEquals(borrowed, provider.ResolveRequired<Business>()));
	borrowed.Region = "east";
	var resolver = new Resolver(catalog, provider);
	var run = new Attempt(resolver.ResolveAsync);
	await run.ExecuteAsync([(entry, first)], contexts =>
	{
		borrowed.Region = "west";
		Expect<InvalidOperationException>(() => twin.GetInputs(contexts[0]));
	});
	Ensure(run.Opened.Single() == (day, "east") && borrowed.Calls == 1 && !borrowed.Disposed);

	var next = new Attempt(resolver.ResolveAsync);
	await next.ExecuteAsync([(entry, second)]);
	Ensure(next.Opened.Single() == (day.AddDays(1), "west") && borrowed.Calls == 2 && !borrowed.Disposed);

	var two = new Attempt(resolver.ResolveAsync);
	await two.ExecuteAsync([(entry, first), (entry, second)], contexts =>
	{
		Ensure(contexts[0] != contexts[1] && entry.GetInputs(contexts[0]) != entry.GetInputs(contexts[1]));
	});
	Ensure(two.Opened.SequenceEqual([(day, "west"), (day.AddDays(1), "west")]) && borrowed.Calls == 4);

	var denied = new Attempt(resolver.ResolveAsync) { Allowed = false };
	await RejectAsync<UnauthorizedAccessException>(() => denied.ExecuteAsync([(entry, first)]));
	Ensure(borrowed.Calls == 4 && denied.Opened.Count == 0);

	var missing = new Attempt(null);
	await RejectAsync<InvalidOperationException>(() => missing.ExecuteAsync([(entry, first)]));
	Ensure(missing.Opened.Count == 0);

	var failed = new Attempt(resolver.ResolveAsync);
	await RejectAsync<KeyNotFoundException>(() => failed.ExecuteAsync([(entry, first), (alternate, second)]));
	Ensure(failed.Validated == 1 && failed.Opened.Count == 0);

	var revoked = new Attempt(resolver.ResolveAsync);
	int before = borrowed.Calls;
	await RejectAsync<UnauthorizedAccessException>(() => revoked.ExecuteAsync([(entry, first)], _ => revoked.Allowed = false));
	Ensure(revoked.Validated == 1 && revoked.Opened.Count == 0 && borrowed.Calls == before + 1);

	var bad = new Attempt((_, _, _) => ValueTask.FromResult(new HostValue(new HostRule(rule.Key, rule.Revision, rule.Output), "east")));
	await RejectAsync<InvalidDataException>(() => bad.ExecuteAsync([(entry, first)]));
	Ensure(bad.Validated == 0 && bad.Opened.Count == 0);

	foreach(var invalid in new object[] { "", new string('x', 33), 1L })
	{
		var wrong = new Attempt((_, item, _) => ValueTask.FromResult(new HostValue(item, invalid)));
		await RejectAsync<InvalidDataException>(() => wrong.ExecuteAsync([(entry, first)]));
		Ensure(wrong.Validated == 0 && wrong.Opened.Count == 0);
	}

	using var late = new CancellationTokenSource();
	var ignored = new Attempt(async (_, item, _) =>
	{
		await Task.Yield();
		late.Cancel();
		return new HostValue(item, "east");
	});
	await RejectAsync<OperationCanceledException>(() => ignored.ExecuteAsync([(entry, first)], cancellation: late.Token));
	Ensure(ignored.Validated == 0 && ignored.Opened.Count == 0);
}

Ensure(borrowed.Disposed);
Console.WriteLine("PASS same inputs, borrowed scope, two attempts, two queries, denial, missing rule, preflight failure revocation, invalid values and late cancellation");

// 两个有效读者在实际异步等待中交错，共用静态元数据，分别创建工作作用域。
var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
int waiting = 0;
var east = WorkerAsync("east", first);
var west = WorkerAsync("west", second);
await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
resume.SetResult();
var readers = await Task.WhenAll(east, west);
Ensure(readers[0] != readers[1] && readers.All(item => item is { Disposed: true, Calls: 1, Active: 0 }));
Console.WriteLine("PASS two concurrent readers with separate services and one shared entry");

// 确定性地在取值期间取消。必须等取值任务退出才释放服务。
using var cancellation = new CancellationTokenSource();
Business cancelled;

await using(var scope = root.CreateAsyncScope())
{
	var provider = scope.ServiceProvider;
	cancelled = provider.ResolveRequired<Business>();
	var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
	cancelled.Region = "east";
	cancelled.Pause = token =>
	{
		entered.SetResult();
		return Task.Delay(Timeout.Infinite, token);
	};

	var run = new Attempt(new Resolver(catalog, provider).ResolveAsync);
	var pending = run.ExecuteAsync([(entry, first)], cancellation: cancellation.Token);
	await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
	Ensure(cancelled.Active == 1 && !cancelled.Disposed);
	cancellation.Cancel();
	await RejectAsync<OperationCanceledException>(() => pending);
	Ensure(cancelled.Active == 0 && run.Opened.Count == 0 && run.Validated == 0);
}

Ensure(cancelled.Disposed);
var retry = await WorkerAsync("north", first);
Ensure(retry != cancelled && retry.Disposed && retry.Calls == 1);
Console.WriteLine("PASS cancellation before open, awaited cleanup, fresh retry");

ImmutableArray<QueryBinder.Argument> Bind(DateOnly date) => QueryBinder.Bind(report, dataset.Name, descriptor,
	ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["businessDay"] = date }));

async Task<Business> WorkerAsync(string region, ImmutableArray<QueryBinder.Argument> arguments)
{
	await using var scope = root.CreateAsyncScope();
	var provider = scope.ServiceProvider;
	var service = provider.ResolveRequired<Business>();
	service.Region = region;

	if(!resume.Task.IsCompleted)
	{
		service.Pause = token =>
		{
			if(Interlocked.Increment(ref waiting) == 2)
				ready.SetResult();

			return resume.Task.WaitAsync(token);
		};
	}

	var run = new Attempt(new Resolver(catalog, provider).ResolveAsync);
	await run.ExecuteAsync([(entry, arguments)]);
	Ensure(run.Opened.Single() == ((DateOnly)arguments[0].Value!, region));
	return service;
}

static void Ensure(bool success)
{
	if(!success)
		throw new InvalidOperationException();
}

static void Expect<T>(Action action) where T : Exception
{
	try { action(); }
	catch(T) { return; }

	throw new InvalidOperationException();
}

static async Task RejectAsync<T>(Func<Task> action) where T : Exception
{
	try { await action(); }
	catch(T) { return; }

	throw new InvalidOperationException();
}

// 固定一个工作区。实际宿主另行核对来源身份、驱动、共享修订和批准内容。
file sealed class Registration : IServiceRegistration
{
	#region 公共方法
	public void Register(IServiceCollection services, IConfiguration configuration)
	{
		services.AddScoped<Business>();
		services.AddSingleton(new Item("S42", "region", "salesRegion", 4,
			static (services, cancellation) => services.ResolveRequired<Business>().ReadAsync(cancellation)));
	}
	#endregion

	#region 嵌套类型
	public sealed class Item(string approval, string target, string key, int revision, Func<IServiceProvider, CancellationToken, ValueTask<string>> read)
	{
		#region 公共属性
		public string Approval { get; } = approval;
		public string Target { get; } = target;
		public string Key { get; } = key;
		public int Revision { get; } = revision;
		public Func<IServiceProvider, CancellationToken, ValueTask<string>> Read { get; } = read;
		#endregion
	}
	#endregion
}

file sealed class Catalog
{
	#region 私有变量
	private readonly Dictionary<(string, string, string, int), Registration.Item> _items = new();
	#endregion

	#region 构造函数
	public Catalog(IEnumerable<Registration.Item> items)
	{
		foreach(var item in items)
		{
			if(!_items.TryAdd((item.Approval, item.Target, item.Key, item.Revision), item))
				throw new InvalidOperationException();
		}
	}
	#endregion

	#region 公共方法
	public Registration.Item Find(Entry entry, HostRule rule) => _items[(entry.Approval, rule.Output.Name, rule.Key, rule.Revision)];
	#endregion
}

file sealed class Resolver(Catalog catalog, IServiceProvider services)
{
	#region 公共方法
	public async ValueTask<HostValue> ResolveAsync(Entry entry, HostRule rule, CancellationToken cancellation)
	{
		var item = catalog.Find(entry, rule);
		return new HostValue(rule, await item.Read(services, cancellation));
	}
	#endregion
}

file sealed class Business : IAsyncDisposable
{
	#region 公共属性
	public string Region { get; set; } = string.Empty;
	public Func<CancellationToken, Task>? Pause { get; set; }
	public int Calls { get; private set; }
	public int Active { get; private set; }
	public bool Disposed { get; private set; }
	#endregion

	#region 公共方法
	public async ValueTask<string> ReadAsync(CancellationToken cancellation)
	{
		ObjectDisposedException.ThrowIf(this.Disposed, this);
		this.Calls++;
		this.Active++;

		try
		{
			if(this.Pause != null)
				await this.Pause(cancellation);
			else
				await Task.Yield();

			cancellation.ThrowIfCancellationRequested();
			return this.Region;
		}
		finally
		{
			this.Active--;
		}
	}

	public ValueTask DisposeAsync()
	{
		if(this.Active != 0 || this.Disposed)
			throw new InvalidOperationException();

		this.Disposed = true;
		return ValueTask.CompletedTask;
	}
	#endregion
}

file sealed class HostRule(string key, int revision, QueryDescriptor.Parameter output)
{
	#region 公共属性
	public string Key { get; } = key;
	public int Revision { get; } = revision;
	public QueryDescriptor.Parameter Output { get; } = output;
	#endregion
}

file readonly struct HostValue(HostRule rule, object value)
{
	#region 公共属性
	public HostRule Rule { get; } = rule;
	public object Value { get; } = value;
	#endregion
}

// 单个样例的命令输入用不可变二元组数组表示。完整的第二段绑定在 SharedDatasetBinderChecks 中独立验证。
file sealed class Entry(string approval, QueryDescriptor descriptor, HostRule rule)
{
	#region 公共属性
	public string Approval { get; } = approval;
	public HostRule Rule { get; } = rule;
	#endregion

	#region 公共方法
	public ImmutableArray<(string Name, object Value)> GetInputs(Context context) =>
		ReferenceEquals(context.Entry, this) ? context.Inputs : throw new InvalidOperationException();

	public Context Prepare(ImmutableArray<QueryBinder.Argument> arguments, HostValue value)
	{
		if(arguments.Length != 1 || !ReferenceEquals(arguments[0].Parameter, descriptor.Parameters[0]) || arguments[0].Value is not DateOnly date ||
			!ReferenceEquals(this.Rule, value.Rule) || value.Value is not string region || string.IsNullOrWhiteSpace(region) || region.Length > this.Rule.Output.Length)
			throw new InvalidDataException();

		return new Context(this, arguments, [("date", date), ("region", region)]);
	}
	#endregion
}

file sealed class Context(Entry entry, ImmutableArray<QueryBinder.Argument> arguments, ImmutableArray<(string Name, object Value)> inputs)
{
	#region 公共属性
	public ImmutableArray<QueryBinder.Argument> Arguments { get; } = arguments;
	internal Entry Entry { get; } = entry;
	internal ImmutableArray<(string Name, object Value)> Inputs { get; } = inputs;
	#endregion
}

file sealed class Attempt(Func<Entry, HostRule, CancellationToken, ValueTask<HostValue>>? resolve)
{
	#region 公共属性
	public bool Allowed { get; set; } = true;
	public int Validated { get; private set; }
	public List<(DateOnly, string)> Opened { get; } = [];
	#endregion

	#region 公共方法
	public async Task ExecuteAsync((Entry Entry, ImmutableArray<QueryBinder.Argument> Arguments)[] queries,
		Action<Context[]>? between = null, CancellationToken cancellation = default)
	{
		// 测试专用的观测数组用于断言两个阶段得到的是同一份实参。驱动无需保留此数组。
		var contexts = new Context[queries.Length];
		var observed = new ImmutableArray<(string Name, object Value)>[queries.Length];

		for(int i = 0; i < queries.Length; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			var (entry, arguments) = queries[i];
			this.Authorize();

			if(resolve == null)
				throw new InvalidOperationException();

			var host = await resolve(entry, entry.Rule, cancellation);
			cancellation.ThrowIfCancellationRequested();
			contexts[i] = entry.Prepare(arguments, host);
			observed[i] = entry.GetInputs(contexts[i]);

			if(observed[i].Length != 2 || contexts[i].Arguments.Length != 1)
				throw new InvalidDataException();

			this.Validated++;
		}

		between?.Invoke(contexts);

		for(int i = 0; i < queries.Length; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			this.Authorize();
			var inputs = queries[i].Entry.GetInputs(contexts[i]);

			if(inputs != observed[i])
				throw new InvalidOperationException();

			this.Opened.Add(((DateOnly)inputs[0].Value, (string)inputs[1].Value));
		}
	}
	#endregion

	#region 私有方法
	private void Authorize()
	{
		if(!this.Allowed)
			throw new UnauthorizedAccessException();
	}
	#endregion
}
