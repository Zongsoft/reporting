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
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Security.Cryptography;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime;

// 实验只模拟门店共享入口。子进程自行加载夹具和批准内容，标准输入只传递测试用的发布信息。
const string ROOT = "docs/evaluation/http";
var definition = await File.ReadAllBytesAsync(Path.Combine(ROOT, "targets-shared.rptj"));
var mapping = await File.ReadAllBytesAsync(Path.Combine(ROOT, "Targets.httpx"));
var shared = await File.ReadAllBytesAsync(Path.Combine(ROOT, "targets.definition.json"));
var loaded = await ReportDefinitionReader.ReadAsync(new MemoryStream(definition));
var builder = (loaded.Definition ?? throw new InvalidDataException()).ToBuilder();
var dataset = builder.Datasets[0];
var original = (DatasetBinding.Shared)dataset.Binding;
var key = new RevisionReference(original.Reference, original.Revision);
builder.Parameters.Add(new("previousDay", "Previous", FieldType.Date, true, false));
builder.Datasets.Add(new("prior", new DatasetBinding.Shared(key.Reference, key.Revision,
	[new("day", "previousDay")]), dataset.Schema));
var report = builder.Build();
var upgrade = report.ToBuilder();

for(int i = 0; i < upgrade.Datasets.Count; i++)
{
	var previous = upgrade.Datasets[i];
	var binding = (DatasetBinding.Shared)previous.Binding;
	upgrade.Datasets[i] = new DatasetDefinition(previous.Name, new DatasetBinding.Shared(binding.Reference, 4, binding.Arguments), previous.Schema);
}

var revised = upgrade.Build();
var documents = new Dictionary<int, (ReportDefinition Report, string Content)>
{
	[6] = (report, await GetContentAsync(report)),
	[7] = (revised, await GetContentAsync(revised)),
};
var approved = Load("S42");
var release = Compile(approved, 6);

if(args is ["--worker"])
{
	var input = await Console.In.ReadToEndAsync();
	var transferred = JsonSerializer.Deserialize<Release>(input) ?? throw new InvalidDataException();
	var worker = Match(transferred, approved);
	var result = Invoke(report, worker);
	Console.WriteLine($"{Environment.ProcessId} {result[0].DayNumber} {result[1].DayNumber}");
	return;
}

Ensure(args.Length == 0);
Ensure(release.Dependencies.Length == 1 && release.Uses.Length == 2 && release.Uses.All(u => u.RequestId == "S42"));
Ensure(!typeof(Requirement).GetProperties().Any(p => p.PropertyType == typeof(Entry) || p.PropertyType == typeof(QueryDescriptor)));
var days = Invoke(report, approved);
Ensure(days.SequenceEqual([new DateOnly(2026, 12, 16), new DateOnly(2026, 12, 15)]));
Console.WriteLine("PASS two datasets, one fixed requirement, two independent mappings");

// 启动同一实验的全新进程。父子进程均把仓库内夹具当作受信本地存储，不传递 CLR 计划。
var wire = JsonSerializer.Serialize(release);
Ensure(!wire.Contains("salesRegion", StringComparison.Ordinal) && !wire.Contains("Sales.Targets.Daily", StringComparison.Ordinal));
var path = Environment.ProcessPath ?? throw new InvalidOperationException();
var start = new ProcessStartInfo(path)
{
	UseShellExecute = false,
	CreateNoWindow = true,
	RedirectStandardInput = true,
	RedirectStandardOutput = true,
	RedirectStandardError = true,
};

if(string.Equals(Path.GetFileNameWithoutExtension(path), "dotnet", StringComparison.OrdinalIgnoreCase))
	start.ArgumentList.Add(typeof(Entry).Assembly.Location);

start.ArgumentList.Add("--worker");

using(var child = Process.Start(start) ?? throw new InvalidOperationException())
{
	var stdout = child.StandardOutput.ReadToEndAsync();
	var stderr = child.StandardError.ReadToEndAsync();
	await child.StandardInput.WriteAsync(wire);
	child.StandardInput.Close();
	await child.WaitForExitAsync();

	if(child.ExitCode != 0)
		throw new InvalidOperationException(await stderr);

	Ensure(child.Id != Environment.ProcessId && (await stdout).Trim() == $"{child.Id} {days[0].DayNumber} {days[1].DayNumber}");
}

Console.WriteLine("PASS separate process reconstructed metadata and produced both dates");

var rebuilt = Load("S42");
Ensure(!ReferenceEquals(approved.Dependency.Descriptor, rebuilt.Dependency.Descriptor));
Ensure(!ReferenceEquals(approved.Dependency.Descriptor.Parameters[0], rebuilt.Dependency.Descriptor.Parameters[0]));
Ensure(Invoke(report, Match(release, rebuilt)).SequenceEqual(days));
var localArguments = QueryBinder.Bind(report, "targets", rebuilt.Dependency.Descriptor,
	ParameterValues.Bind(report.Parameters, new Dictionary<string, object?> { ["businessDay"] = days[0], ["previousDay"] = days[1] }));
var context = new Context(rebuilt, localArguments);
Ensure(context.GetInputs(rebuilt) == localArguments);
var rejected = 0;
Reject(() => context.GetInputs(approved));
Console.WriteLine("PASS equivalent release cannot substitute an entry from a different local catalog");
rejected = 0;
Reject(() => Match(release, Load("S42", workspace: "B")));
Reject(() => Match(release, Load("S43")));
Reject(() => Match(release, Load("S42", driver: "http-2")));
Reject(() => Match(release, Load("S42", command: 4)));
Reject(() => Match(release, Load("S42", source: 8)));
Reject(() => Match(release, Load("S42", rule: 5)));
Reject(() => Match(release, Load("S42", region: "westOnly")));
Reject(() => Match(release, Load("S42", canOmit: true)));
Reject(() => Match(release, Load("S42", revision: 3)));
var edited = JsonSerializer.Deserialize<Release>(wire)!;
edited.Uses[1].Name = "targets";
Reject(() => Match(edited, rebuilt));
var changed = JsonSerializer.Deserialize<Release>(wire)!;
changed.ReportContent = "different";
Reject(() => Match(changed, rebuilt));
var removed = JsonSerializer.Deserialize<Release>(wire)!;
removed.Dependencies = [];
Reject(() => Match(removed, rebuilt));
Console.WriteLine($"PASS local identity rebuilt, {rejected} incompatible or malformed releases rejected");

// 旧运行在预检后暂停。切换到下一目录，直到旧运行结束才能回收原装配。
var next = Load("S77", driver: "http-2", command: 4, revision: 4);
var newer = Compile(next, 7);
var directory = new DirectoryView(approved);
var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var inFlight = directory.RunAsync(release, Match, ready, pause);
await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
var drained = directory.Switch(next);
Ensure(!drained.IsCompleted);
await RejectAsync(() => directory.RunAsync(release, Match));
Ensure(await directory.RunAsync(newer, Match) == "S77");
pause.SetResult();
Ensure(await inFlight == "S42");
await drained;
Ensure(directory.Active == 0);
Ensure(Invoke(report, Match(release, rebuilt)).SequenceEqual(days));
Console.WriteLine("PASS new directory switched, old run drained, old release replayed only on matching worker");

var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var authorized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var denied = directory.RunAsync(newer, Match, authorized, held);
await authorized.Task.WaitAsync(TimeSpan.FromSeconds(10));
directory.Revoke("S77");
held.SetResult();
await RejectAsync(() => denied);
Ensure(directory.Active == 0 && directory.Opens == 2);
Console.WriteLine("PASS revocation after validation stopped the open");

Entry Load(string id, string workspace = "A", string driver = "http-1", int command = 3,
	int source = 7, int rule = 4, string region = "reader", bool canOmit = false, int revision = 2)
{
	var descriptor = new QueryDescriptor([new("day", FieldType.Date, false, canOmit)], dataset.Schema);
	var sharedKey = new RevisionReference(key.Reference, revision);
	// 固定顺序的本地测试摘要，只检验变化检测，不作为产品的跨版本编码规范或授权凭据。
	var proof = Digest(new
	{
		id,
		driver,
		command,
		source,
		rule,
		region,
		sharedKey,
		SourceId = "sales",
		Mapping = Convert.ToHexString(SHA256.HashData(mapping)),
		Definition = Convert.ToHexString(SHA256.HashData(shared)),
		descriptor.Parameters,
		descriptor.Schema.Fields,
	});
	return new Entry(workspace, new Dependency(sharedKey, new Requirement { RequestId = id, Proof = proof }, descriptor));
}

static async Task<string> GetContentAsync(ReportDefinition report)
{
	using var output = new MemoryStream();
	var result = await ReportDefinitionWriter.WriteAsync(output, report, ReportDefinitionFormat.Json);
	Ensure(result.Succeeded);
	return Convert.ToHexString(SHA256.HashData(output.ToArray()));
}

Release Compile(Entry item, int revision)
{
	var (document, reportContent) = documents[revision];
	var dependencies = new Dictionary<string, Requirement>(StringComparer.Ordinal);
	var uses = new List<Use>();
	var dependency = item.Dependency;

	foreach(var local in document.Datasets)
	{
		var binding = (DatasetBinding.Shared)local.Binding;
		Ensure(dependency.Shared == new RevisionReference(binding.Reference, binding.Revision));
		Ensure(QueryBinder.Validate(report, local.Name, dependency.Descriptor).IsEmpty);
		dependencies.TryAdd(dependency.Requirement.RequestId, dependency.Requirement);
		uses.Add(new Use { Name = local.Name, RequestId = dependency.Requirement.RequestId });
	}

	return new Release { Workspace = item.Workspace, ReportRevision = revision, ReportContent = reportContent, Dependencies = [.. dependencies.Values], Uses = [.. uses] };
}

Entry Match(Release expected, Entry local)
{
	var (document, reportContent) = documents[expected.ReportRevision];
	if(expected.Workspace != local.Workspace || expected.ReportContent != reportContent ||
		expected.Dependencies.Length != 1 || expected.Uses.Length != document.Datasets.Count)
		throw new InvalidDataException();

	var required = expected.Dependencies[0];
	var available = local.Dependency.Requirement;

	if(required.RequestId != available.RequestId || required.Proof != available.Proof)
		throw new InvalidDataException();

	for(int i = 0; i < document.Datasets.Count; i++)
	{
		var use = expected.Uses[i];
		var binding = (DatasetBinding.Shared)document.Datasets[i].Binding;

		if(use.Name != document.Datasets[i].Name || use.RequestId != required.RequestId ||
			local.Dependency.Shared != new RevisionReference(binding.Reference, binding.Revision))
			throw new InvalidDataException();
	}

	return local;
}

static ImmutableArray<DateOnly> Invoke(ReportDefinition report, Entry entry)
{
	var values = ParameterValues.Bind(report.Parameters, new Dictionary<string, object?>
	{
		["businessDay"] = new DateOnly(2026, 12, 16),
		["previousDay"] = new DateOnly(2026, 12, 15),
	});
	var descriptor = entry.Dependency.Descriptor;
	var result = ImmutableArray.CreateBuilder<DateOnly>(report.Datasets.Count);

	foreach(var dataset in report.Datasets)
	{
		var inputs = QueryBinder.Bind(report, dataset.Name, descriptor, values);
		Ensure(ReferenceEquals(inputs.Single().Parameter, descriptor.Parameters[0]));
		result.Add((DateOnly)inputs[0].Value!);
	}

	return result.MoveToImmutable();
}

static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

static void Ensure(bool valid)
{
	if(!valid)
		throw new InvalidOperationException();
}

void Reject(Action action)
{
	try { action(); }
	catch(InvalidDataException) { rejected++; return; }

	throw new InvalidOperationException();
}

static async Task RejectAsync(Func<Task> action)
{
	try { await action(); }
	catch(InvalidDataException) { return; }

	throw new InvalidOperationException();
}

file sealed class Release
{
	#region 公共属性
	public required string Workspace { get; init; }
	public required int ReportRevision { get; init; }
	public required string ReportContent { get; set; }
	public required Requirement[] Dependencies { get; set; }
	public required Use[] Uses { get; init; }
	#endregion
}

file sealed class Use
{
	#region 公共属性
	public required string Name { get; set; }
	public required string RequestId { get; init; }
	#endregion
}

file sealed class Requirement
{
	#region 公共属性
	public required string RequestId { get; init; }
	public required string Proof { get; init; }
	#endregion
}

file sealed class Dependency(RevisionReference shared, Requirement requirement, QueryDescriptor descriptor)
{
	#region 公共属性
	public RevisionReference Shared { get; } = shared;
	public Requirement Requirement { get; } = requirement;
	public QueryDescriptor Descriptor { get; } = descriptor;
	#endregion
}

file sealed class Entry(string workspace, Dependency dependency)
{
	#region 公共属性
	public string Workspace { get; } = workspace;
	public Dependency Dependency { get; } = dependency;
	#endregion
}

// 这里只验证调用归属，输入数组代用第一段实参。第二段命令形参与实际区域由前两份实验覆盖。
file sealed class Context(Entry entry, ImmutableArray<QueryBinder.Argument> inputs)
{
	#region 公共方法
	public ImmutableArray<QueryBinder.Argument> GetInputs(Entry expected) =>
		ReferenceEquals(expected, entry) ? inputs : throw new InvalidDataException();
	#endregion
}

// 只模拟一个工作区内切换目录及等待借用结束。实际卸载由进程或插件宿主管理。
file sealed class DirectoryView(Entry entry)
{
	#region 私有变量
	private readonly object _sync = new();
	private readonly HashSet<string> _revoked = new(StringComparer.Ordinal);
	private Version _current = new(entry);
	private int _opens;
	#endregion

	#region 公共属性
	public int Active
	{
		get
		{
			lock(_sync)
				return _current.Active;
		}
	}
	public int Opens
	{
		get
		{
			lock(_sync)
				return _opens;
		}
	}
	#endregion

	#region 公共方法
	public void Revoke(string id)
	{
		lock(_sync)
			_revoked.Add(id);
	}

	public Task Switch(Entry item)
	{
		lock(_sync)
		{
			var previous = _current;
			_current = new Version(item);
			previous.Retired = true;

			if(previous.Active == 0)
				previous.Drained.TrySetResult();

			return previous.Drained.Task;
		}
	}

	public async Task<string> RunAsync(Release release, Func<Release, Entry, Entry> match,
		TaskCompletionSource? ready = null, TaskCompletionSource? pause = null)
	{
		Version selected;

		lock(_sync)
		{
			selected = _current;
			selected.Active++;
		}

		try
		{
			var current = match(release, selected.Item);
			var id = current.Dependency.Requirement.RequestId;

			lock(_sync)
			{
				if(_revoked.Contains(id))
					throw new InvalidDataException();
			}

			ready?.SetResult();

			if(pause != null)
				await pause.Task.WaitAsync(TimeSpan.FromSeconds(30));

			lock(_sync)
			{
				if(_revoked.Contains(id))
					throw new InvalidDataException();

				_opens++;
			}

			return id;
		}
		finally
		{
			lock(_sync)
			{
				selected.Active--;

				if(selected.Active == 0 && selected.Retired)
					selected.Drained.TrySetResult();
			}
		}
	}
	#endregion

	#region 嵌套类型
	private sealed class Version(Entry item)
	{
		public Entry Item { get; } = item;
		public int Active { get; set; }
		public bool Retired { get; set; }
		public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}
	#endregion
}
