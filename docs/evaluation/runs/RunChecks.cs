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

#:property PublishAot=false
#:property Nullable=enable
#:package Zongsoft.Core@8.7.0
#:package Zongsoft.Data@8.2.0
#:package Zongsoft.Data.SQLite@4.1.0
#:package Zongsoft.Data.MySql@8.1.0
#:package Zongsoft.Data.PostgreSql@2.1.0
#:package Microsoft.Data.Sqlite@11.0.0

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Data.Common;
using System.Security.Cryptography;

using Zongsoft.Data;
using Zongsoft.Data.Metadata.Profiles;
using Zongsoft.Data.Transactions;
using Zongsoft.Data.MySql;
using Zongsoft.Data.PostgreSql;
using Zongsoft.Data.SQLite;

#region 评审环境
// 各方言只在隔离的临时数据库中运行。
const string ROOT = "docs/evaluation/runs";
const string NAME = "RunReview";
var dialect = args.Length == 0 ? "sqlite" : args.Single();
var file = Path.Combine(Path.GetTempPath(), $"runs-{Guid.NewGuid():N}.db");
var loader = new MetadataFileLoader(ROOT);
var mapping = new Mapping.LoaderCollection(loader).GetMapping();

try
{
	var port = Environment.GetEnvironmentVariable("REPORTING_REVIEW_PORT");
	var credential = Environment.GetEnvironmentVariable("REPORTING_REVIEW_PASSWORD");

	if(dialect != "sqlite" && (!ushort.TryParse(port, out var number) || number == 0 || !Guid.TryParseExact(credential, "D", out _)))
		throw new InvalidOperationException();

	var token = CancellationToken.None;
	var source = dialect switch
	{
		"sqlite" => $"DataSource={file};Pooling=false;PRAGMA:foreign_keys=ON;Default Timeout=10",
		"mysql" => $"Server=127.0.0.1;Port={port};Database=catalog;UserName=review;Password={credential};AllowPublicKeyRetrieval=true;Pooling=false",
		"postgres" => $"Server=127.0.0.1;Port={port};Database=catalog;UserName=review;Password={credential};Pooling=false",
		_ => throw new ArgumentException(nameof(dialect)),
	};

	await using(DbConnection connection = dialect switch
	{
		"sqlite" => new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"),
		"mysql" => new MySqlConnector.MySqlConnection($"Server=127.0.0.1;Port={port};Database=catalog;User ID=review;Password={credential};AllowPublicKeyRetrieval=true;Pooling=false"),
		_ => new Npgsql.NpgsqlConnection($"Host=127.0.0.1;Port={port};Database=catalog;Username=review;Password={credential};Pooling=false"),
	})
	{
		await connection.OpenAsync(token);
		await using var ddl = connection.CreateCommand();
		ddl.CommandText = await File.ReadAllTextAsync($"{ROOT}/runs.{dialect}.sql", token);
		await ddl.ExecuteNonQueryAsync(token);
		Console.WriteLine($"{dialect} {connection.ServerVersion}");
	}

	Zongsoft.Configuration.IConnectionSettings settings;

	if(dialect == "sqlite")
	{
		DataEnvironment.Drivers.Add(SQLiteDriver.Instance);
		settings = Zongsoft.Data.SQLite.Configuration.SQLiteConnectionSettingsDriver.Instance.GetSettings(NAME, source);
	}
	else if(dialect == "mysql")
	{
		DataEnvironment.Drivers.Add(MySqlDriver.Instance);
		settings = Zongsoft.Data.MySql.Configuration.MySqlConnectionSettingsDriver.Instance.GetSettings(NAME, source);
	}
	else
	{
		DataEnvironment.Drivers.Add(PostgreSqlDriver.Instance);
		settings = Zongsoft.Data.PostgreSql.Configuration.PostgreSqlConnectionSettingsDriver.Instance.GetSettings(NAME, source);
	}

	var access = DataAccessorProvider.Instance.GetAccessor(NAME, new DataAccessOptions([settings], mapping: mapping));
	await using var owner = (IAsyncDisposable)access;
	await VerifyAsync(new Store(access, Guid.NewGuid().ToString("N")));
}
finally
{
	if(dialect == "sqlite")
		File.Delete(file);
}
#endregion

#region 交错验证
static async Task VerifyAsync(Store store)
{
	var directory = Directory.CreateTempSubdirectory("reporting-sealed-");
	var path = directory.FullName;

	try
	{
		var op = Guid.NewGuid().ToString("N");
		var run = await store.InsertAsync(op);
		await RejectAsync(() => store.InsertAsync(op), "operation uniqueness");
		var other = await store.InsertAsync(op, "bob");
		Ensure((await store.ScanAsync(1)).Length == 1 && (await store.ScanAsync(2)).Contains(other));
		await RejectAsync(async () => await store.BreakAsync(run), "Ready without a manifest");
		Ensure(await store.CancelAsync(other) && !await store.CancelAsync(other));
		Ensure((await store.ReadAsync(other, true)) is { State: Store.CANCELLED, Input: null, Attempt: 0 });
		Ensure((await store.ScanAsync(4)).Single() == run);
		Console.WriteLine("PASS 1  One table, operation uniqueness, null snapshot keys, bounded scan, shape constraint, queue cancellation");

		var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => store.AcquireAsync(run))));
		var first = claims.OfType<Lease>().Single();
		Ensure(first.Attempt == 1 && await store.RenewAsync(first, Store.FETCHING));
		Ensure(!await store.RenewAsync(first, Store.PREPARING));
		Ensure(await store.RenewAsync(first, Store.COMMITTING));
		var stale = Candidate.Seal(path, store.Workspace, first);
		Ensure(!await store.CanDeleteSnapshotAsync(stale) && (await store.ReadAsync(run)).SnapshotId == null);
		await store.MakeDueAsync(run);
		Ensure(!await store.CommitAsync(first, stale) && (await store.ScanAsync(1)).Single() == run);
		var next = await ClaimAsync(run);
		Ensure(next.Attempt == 2 && next.Id != first.Id && first.ExecutionTime == next.ExecutionTime);
		Ensure(!await store.RenewAsync(first, Store.COMMITTING) && !await store.RetryAsync(first));
		Ensure(!await store.CommitAsync(first, stale) && !await store.CommitAsync(next, stale));
		Ensure(await store.CanDeleteSnapshotAsync(stale));
		Console.WriteLine("PASS 2  Eight contenders, one owner, expiry takeover, no stale writes or adoption, prior candidate reclaimable");

		var fresh = Candidate.Seal(path, store.Workspace, next);
		Ensure(!await store.CommitAsync(next, fresh, rollback: true));
		Ensure((await store.ReadAsync(run, true)) is { State: Store.RUNNING, SnapshotId: null, SnapshotManifest: null });
		Ensure(!await store.CanDeleteSnapshotAsync(fresh));
		Ensure(await store.GetSnapshotAsync(run, fresh.Id) == null);
		_ = await store.CommitAsync(next, fresh);
		var ready = await store.ReadAsync(run, true);
		Ensure(ready is { State: Store.READY, NextTime: null, Stage: null, LeaseId: null, Input: null } &&
			ready.SnapshotId == fresh.Id && ready.SnapshotManifest!.SequenceEqual(fresh.Manifest));
		Ensure(!await store.CommitAsync(next, fresh) && !await store.CancelAsync(run) && !await store.CanDeleteSnapshotAsync(fresh));
		var collision = await ClaimAsync(await store.InsertAsync());
		var duplicate = Candidate.Seal(path, store.Workspace, collision, fresh.Id);
		await RejectAsync(() => store.CommitAsync(collision, duplicate), "snapshot uniqueness");
		Ensure((await store.ReadAsync(collision.RunId)).State == Store.RUNNING);
		Ensure(await store.CancelAsync(collision.RunId) && !await store.CommitAsync(collision, duplicate));
		Ensure((await store.ReadAsync(collision.RunId, true)) is { State: Store.CANCELLED, SnapshotManifest: null });
		Console.WriteLine("PASS 3  Rollback, lost reply, one Ready association per snapshot, cancelled candidates stay private");

		var entry = await store.GetSnapshotAsync(run, fresh.Id) ?? throw new InvalidDataException();
		Ensure(entry.Attempt == 2 && entry.SnapshotManifest!.SequenceEqual(fresh.Manifest));
		Ensure((await store.ReadAsync(run)).SnapshotManifest == null);
		Ensure(await store.GetSnapshotAsync(run, stale.Id) == null && await store.GetSnapshotAsync(other, fresh.Id) == null);
		Ensure(await store.InWorkspace(Guid.NewGuid().ToString("N")).GetSnapshotAsync(run, fresh.Id) == null);
		var expiry = entry.SnapshotExpiry!.Value;
		var before = store.At(expiry - 1);
		var after = store.At(expiry);
		Ensure(await before.GetSnapshotAsync(run, fresh.Id) != null && !await before.CanDeleteSnapshotAsync(fresh));
		Ensure(await after.GetSnapshotAsync(run, fresh.Id) == null && await after.CanDeleteSnapshotAsync(fresh));
		Ensure((await after.ReadAsync(run)).State == Store.READY);
		Console.WriteLine("PASS 3b Two snapshot operations, workspace and identity filters, exact expiry, Ready preserved");

		var retry = await ClaimAsync(await store.InsertAsync());
		Ensure(await store.RetryAsync(retry) && await store.AcquireAsync(retry.RunId) == null);
		Ensure((await store.ReadAsync(retry.RunId, true)) is { State: Store.QUEUED, Attempt: 1, Stage: null, LeaseId: null, Input: not null });
		await store.MakeDueAsync(retry.RunId);
		var retried = await ClaimAsync(retry.RunId);
		Ensure(retried.Attempt == 2 && retried.ExecutionTime == retry.ExecutionTime);
		Ensure(await store.CancelAsync(retry.RunId) && !await store.RenewAsync(retried, Store.COMMITTING));
		await store.MakeDueAsync(retry.RunId);
		Ensure(await store.AcquireAsync(retry.RunId) == null && (await store.ReadAsync(retry.RunId)).State == Store.CANCELLED);
		var expired = await store.InsertAsync(expired: true);
		Ensure(await store.AcquireAsync(expired) == null && (await store.ReadAsync(expired)).State == Store.TIMEDOUT);
		var exhausted = await store.InsertAsync();

		for(int i = 1; i <= 3; i++)
		{
			Ensure((await ClaimAsync(exhausted)).Attempt == i);
			await store.MakeDueAsync(exhausted);
		}

		Ensure(await store.AcquireAsync(exhausted) == null && (await store.ReadAsync(exhausted)) is { State: Store.FAILED, Attempt: 3 });
		Console.WriteLine("PASS 4  Retry delay, stable execution time, abandoned cancellation, deadline and attempt limit");

		var blocked = await ClaimAsync(await store.InsertAsync());
		var sealedItem = Candidate.Seal(path, store.Workspace, blocked);
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var holder = Task.Run(() => store.HoldAsync(blocked.RunId, entered, release.Task));
		await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
		var waiting = Task.Run(async () =>
		{
			pending.SetResult();
			return await store.CommitAsync(blocked, sealedItem);
		});
		await pending.Task;
		await Task.Delay(150);
		var delayed = !waiting.IsCompleted;
		release.SetResult();
		Ensure(await holder && !await waiting && delayed);
		Ensure((await store.ReadAsync(blocked.RunId)).State == Store.RUNNING && !await store.CanDeleteSnapshotAsync(sealedItem));
		Ensure((await ClaimAsync(blocked.RunId)).Attempt == 2 && await store.CanDeleteSnapshotAsync(sealedItem));
		Console.WriteLine("PASS 5  Contended writer sees the expiry established by the lock holder, cleanup waits for fencing");

		var successes = 0;
		for(int i = 0; i < 12; i++)
		{
			var lease = await ClaimAsync(await store.InsertAsync());
			var candidate = Candidate.Seal(path, store.Workspace, lease);
			var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var cancel = Task.Run(async () => { await gate.Task; return await store.CancelAsync(lease.RunId); });
			var commit = Task.Run(async () => { await gate.Task; return await store.CommitAsync(lease, candidate); });
			gate.SetResult();
			await Task.WhenAll(cancel, commit);
			var actual = await store.ReadAsync(lease.RunId, true);
			Ensure(cancel.Result != commit.Result && await store.CanDeleteSnapshotAsync(candidate) == cancel.Result);

			if(commit.Result)
			{
				successes++;
				Ensure(actual.State == Store.READY && actual.SnapshotId == candidate.Id && actual.SnapshotManifest!.SequenceEqual(candidate.Manifest));
			}
			else
				Ensure(actual is { State: Store.CANCELLED, SnapshotId: null, SnapshotManifest: null });
		}

		Console.WriteLine($"PASS 6  12 cancel/commit races: ready={successes}, cancelled={12 - successes}, no partial publication");
	}
	finally
	{
		foreach(var file in directory.GetFiles())
			file.Delete();

		directory.Delete();
	}

	async Task<Lease> ClaimAsync(string id)
	{
		var lease = await store.AcquireAsync(id) ?? throw new InvalidOperationException();
		Ensure(await store.RenewAsync(lease, Store.FETCHING) && await store.RenewAsync(lease, Store.COMMITTING));
		return lease;
	}
}

static async Task RejectAsync(Func<Task> write, string name)
{
	try
	{
		await write();
	}
	catch(Exception error) when(error is DbException or Zongsoft.Data.DataException)
	{
		Console.WriteLine($"  {name}: {error.GetType().Name}");
		return;
	}

	throw new InvalidOperationException(name);
}

static void Ensure(bool condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
{
	if(!condition)
		throw new InvalidOperationException($"Assertion failed at {line}");
}
#endregion

#region 持久化投影
// 状态码仅供本次实验。只装配被测字段，绝不透出实际请求或工作器身份。
internal sealed class Running
{
	public string RunId { get; set; } = "";
	public string ReportId { get; set; } = "";
	public int PublicationVersion { get; set; }
	public short State { get; set; }
	public short? Stage { get; set; }
	public int Attempt { get; set; }
	public long Deadline { get; set; }
	public long? ExecutionTime { get; set; }
	public long? NextTime { get; set; }
	public long? CancellationTime { get; set; }
	public string? LeaseId { get; set; }
	public string? SnapshotId { get; set; }
	public long? SnapshotExpiry { get; set; }
	public string? ErrorCode { get; set; }
	public byte[]? SnapshotManifest { get; set; }
	public byte[]? Input { get; set; }
}

internal sealed class Lease(string run, int attempt, string id, long started)
{
	public string RunId { get; } = run;
	public int Attempt { get; } = attempt;
	public string Id { get; } = id;
	public long ExecutionTime { get; } = started;
	public bool Matches(Running row) => row.RunId == this.RunId && row.LeaseId == this.Id &&
		row.Attempt == this.Attempt && row.State == Store.RUNNING && row.PublicationVersion == 1;
}

// 候选数据只在私有目录，封存时固定归属。实验以一个小文件代替分片。
internal sealed class Candidate
{
	private Candidate(string workspace, Lease owner, string id, byte[] manifest)
	{
		this.Workspace = workspace;
		this.Owner = owner;
		this.Id = id;
		this.Manifest = manifest;
	}

	public string Workspace { get; }
	public Lease Owner { get; }
	public string Id { get; }
	public byte[] Manifest { get; }

	public static Candidate Seal(string directory, string workspace, Lease owner, string? id = null)
	{
		id ??= Guid.NewGuid().ToString("N");
		var body = Encoding.UTF8.GetBytes("sales,45");
		var digest = Convert.ToHexString(SHA256.HashData(body));
		var manifest = Encoding.UTF8.GetBytes($"{workspace}/{owner.RunId}/{owner.Attempt}/{id}/stores/1/{digest}");
		var file = Path.Combine(directory, $"{owner.RunId}-{owner.Attempt}-{id}");
		using var stream = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
		stream.Write(body);
		stream.Flush(true);
		return new(workspace, owner, id, manifest);
	}
}
#endregion

internal sealed class Store(IDataAccessor data, string workspace, long? testTime = null)
{
	#region 常量与配置
	private const string ENTITY = "Reporting.Running";
	private const string HEADER = "RunId,ReportId,PublicationVersion,State,Stage,Attempt,ExecutionTime,NextTime,CancellationTime,SnapshotId,ErrorCode";
	public const short QUEUED = 1, RUNNING = 2, READY = 3, FAILED = 4, CANCELLED = 5, TIMEDOUT = 6;
	public const short PREPARING = 1, FETCHING = 2, COMMITTING = 4;
	public string Workspace { get; } = workspace;

	private static DataExecuteOptions Strict()
	{
		var options = new DataExecuteOptions();
		var property = typeof(IDataExecuteOptions).GetProperty("Strict") ?? throw new MissingMemberException("Use verify.ps1 -CoreAssembly");
		property.SetValue(options, true);
		return options;
	}

	private ConditionCollection Key(string run) => Condition.Equal("WorkspaceId", this.Workspace) & Condition.Equal("RunId", run);
	private async ValueTask<long> TimeAsync() => testTime ?? System.Convert.ToInt64(await data.ExecuteScalarAsync("Reporting.Running.GetTime", Strict(), CancellationToken.None));
	#endregion

	#region 受理与读取
	public async Task<string> InsertAsync(string? operation = null, string actor = "alice", bool expired = false)
	{
		var now = await this.TimeAsync();
		var id = Guid.NewGuid().ToString("N");
		var count = await data.InsertAsync(ENTITY, new
		{
			WorkspaceId = this.Workspace,
			RunId = id,
			ReportId = "stores",
			PublicationVersion = 1,
			ActorId = actor,
			SubjectId = actor,
			OperationId = operation ?? Guid.NewGuid().ToString("N"),
			IntentDigest = SHA256.HashData("day=2026-12-17"u8),
			Input = new byte[] { 1, 2, 3 },
			SubmittedTime = expired ? now - 2000 : now,
			Deadline = expired ? now - 1000 : now + 300000,
			NextTime = expired ? now - 1000 : now,
			State = QUEUED,
			Attempt = 0,
		}, CancellationToken.None);

		return count == 1 ? id : throw new InvalidOperationException();
	}

	public async Task<Running> ReadAsync(string run, bool inspect = false) =>
		await data.SelectAsync<Running>(ENTITY, this.Key(run), inspect ? HEADER + ",Input,SnapshotManifest,LeaseId" : HEADER,
			CancellationToken.None).SingleAsync();

	// 受信仓储只按运行键、快照号和有效期查询成功清单，不读取原始输入及租约标识。
	public async Task<Running?> GetSnapshotAsync(string run, string snapshot)
	{
		var now = await this.TimeAsync();
		var match = this.Key(run) & Condition.Equal("State", READY) &
			Condition.Equal("SnapshotId", snapshot) & Condition.GreaterThan("SnapshotExpiry", now);

		return await data.SelectAsync<Running>(ENTITY, match,
			"RunId,ReportId,PublicationVersion,Attempt,SnapshotId,SnapshotExpiry,SnapshotManifest", CancellationToken.None).SingleOrDefaultAsync();
	}

	public async Task<string[]> ScanAsync(int limit)
	{
		var due = Condition.Equal("WorkspaceId", this.Workspace) & Condition.LessThanEqual("NextTime", await this.TimeAsync());
		var rows = await data.SelectAsync<Running>(ENTITY, due, "RunId,NextTime", Paging.Limit(limit),
			[Sorting.Ascending("NextTime"), Sorting.Ascending("RunId")], CancellationToken.None).ToArrayAsync();
		return rows.Select(item => item.RunId).ToArray();
	}
	#endregion

	#region 同一事务中的互斥与条件写
	private async Task<T> LockedAsync<T>(string run, Func<Running, long, Task<T>> action, bool rollback = false)
	{
		if(Transaction.Current != null)
			throw new InvalidOperationException();

		await using var tx = new Transaction();
		Parameter[] key = [new("WorkspaceId", this.Workspace), new("RunId", run)];
		var row = await data.ExecuteAsync<Running>("Reporting.Running.LockRun", key, Strict(), CancellationToken.None).SingleAsync();
		var now = await this.TimeAsync();
		var result = await action(row, now);

		if(rollback)
			await tx.RollbackAsync();
		else
			await tx.CommitAsync();

		if(tx.Context.Status != (rollback ? TransactionStatus.Aborted : TransactionStatus.Committed))
			throw new InvalidOperationException();

		return result;
	}

	private async Task<bool> ChangeAsync(Running row, object values)
	{
		var match = this.Key(row.RunId) & Condition.Equal("State", row.State) & Condition.Equal("Attempt", row.Attempt);

		if(row.LeaseId != null)
			match &= Condition.Equal("LeaseId", row.LeaseId);

		return await data.UpdateAsync(ENTITY, values, match, CancellationToken.None) == 1 ? true : throw new InvalidDataException();
	}

	private Task<bool> FinishAsync(Running row, long now, short state, string? error = null, Candidate? ready = null) =>
		this.ChangeAsync(row, new
		{
			State = state,
			Stage = Operand.Constant<short?>(null),
			LeaseId = (string?)null,
			NextTime = Operand.Constant<long?>(null),
			Input = (byte[]?)null,
			CompletedTime = now,
			CancellationTime = Operand.Constant<long?>(state == CANCELLED ? row.CancellationTime ?? now : null),
			ErrorCode = error,
			SnapshotId = ready?.Id,
			SnapshotExpiry = Operand.Constant<long?>(ready == null ? null : now + 86400000),
			SnapshotManifest = ready?.Manifest,
		});
	#endregion

	#region 尝试与终结
	public Task<Lease?> AcquireAsync(string run) => this.LockedAsync<Lease?>(run, async (row, now) =>
	{
		if(row.State is not (QUEUED or RUNNING) || row.NextTime > now)
			return null;

		if(row.CancellationTime != null || row.Deadline <= now || row.Attempt >= 3)
		{
			if(row.CancellationTime != null)
				await this.FinishAsync(row, now, CANCELLED);
			else if(row.Deadline <= now)
				await this.FinishAsync(row, now, TIMEDOUT, "ReportTimedOut");
			else
				await this.FinishAsync(row, now, FAILED, "ReportAttemptsExhausted");

			return null;
		}

		// 实验的固定输入可重开，尝试上限为三次。
		var input = await data.SelectAsync<Running>(ENTITY, this.Key(run), "Input", CancellationToken.None).SingleAsync();

		if(input.Input is not [1, 2, 3])
			throw new InvalidDataException();

		var lease = new Lease(run, checked(row.Attempt + 1), Guid.NewGuid().ToString("N"), row.ExecutionTime ?? now);
		await this.ChangeAsync(row, new
		{
			State = RUNNING,
			Stage = PREPARING,
			lease.Attempt,
			LeaseId = lease.Id,
			lease.ExecutionTime,
			NextTime = Math.Min(row.Deadline, now + 60000),
		});
		return lease;
	});

	public Task<bool> RenewAsync(Lease lease, short stage) => this.LockedAsync(lease.RunId, async (row, now) =>
	{
		if(!lease.Matches(row) || row.CancellationTime != null || row.NextTime <= now || row.Stage > stage)
			return false;

		var expires = Math.Min(row.Deadline, now + 60000);
		return stage == row.Stage && expires == row.NextTime ||
			await this.ChangeAsync(row, new { Stage = stage, NextTime = expires });
	});

	public Task<bool> CancelAsync(string run) => this.LockedAsync(run, (row, now) =>
	{
		if(row.State is not (QUEUED or RUNNING) || row.CancellationTime != null)
			return Task.FromResult(false);

		if(row.Deadline <= now)
			return this.FinishAsync(row, now, TIMEDOUT, "ReportTimedOut");

		return row.State == QUEUED ? this.FinishAsync(row, now, CANCELLED) :
			this.ChangeAsync(row, new { CancellationTime = now });
	});

	public Task<bool> RetryAsync(Lease lease) => this.LockedAsync(lease.RunId, async (row, now) =>
	{
		if(!lease.Matches(row) || row.NextTime <= now || row.CancellationTime != null)
			return false;

		if(row.Attempt >= 3)
			return await this.FinishAsync(row, now, FAILED, "ReportAttemptsExhausted");

		return await this.ChangeAsync(row, new
		{
			State = QUEUED,
			Stage = Operand.Constant<short?>(null),
			LeaseId = (string?)null,
			NextTime = Math.Min(row.Deadline, now + 30000),
		});
	});

	public Task<bool> CommitAsync(Lease lease, Candidate candidate, bool rollback = false) =>
		this.LockedAsync(lease.RunId, async (row, now) =>
		{
			if(!lease.Matches(row) || row.NextTime <= now)
				return false;

			if(row.CancellationTime != null)
			{
				await this.FinishAsync(row, now, CANCELLED);
				return false;
			}

			if(row.Stage != COMMITTING || candidate.Workspace != this.Workspace || !candidate.Owner.Matches(row))
				return false;

			return await this.FinishAsync(row, now, READY, ready: candidate) && !rollback;
		}, rollback);

	// 只裁决元数据，读写者是否退出由调用方另行确认。
	public Task<bool> CanDeleteSnapshotAsync(Candidate candidate) => this.LockedAsync(candidate.Owner.RunId, (row, now) =>
	{
		if(candidate.Workspace != this.Workspace || candidate.Owner.Attempt > row.Attempt)
			return Task.FromResult(false);

		if(row.SnapshotId == candidate.Id)
			return Task.FromResult(row.State == READY && candidate.Owner.Attempt == row.Attempt && row.SnapshotExpiry <= now);

		return Task.FromResult(row.Attempt > candidate.Owner.Attempt || row.State is QUEUED or FAILED or CANCELLED or TIMEDOUT);
	});
	#endregion

	#region 试验控制
	public Store At(long time) => new(data, this.Workspace, time);
	public Store InWorkspace(string id) => new(data, id, testTime);

	public async Task MakeDueAsync(string run)
	{
		if(await data.UpdateAsync(ENTITY, new { NextTime = await this.TimeAsync() }, this.Key(run), CancellationToken.None) != 1)
			throw new InvalidOperationException();
	}

	public Task<bool> HoldAsync(string run, TaskCompletionSource entered, Task release) =>
		this.LockedAsync(run, async (row, now) =>
		{
			entered.SetResult();
			await release.WaitAsync(TimeSpan.FromSeconds(10));
			return await this.ChangeAsync(row, new { NextTime = await this.TimeAsync() });
		});

	public ValueTask<int> BreakAsync(string run) =>
		data.UpdateAsync(ENTITY, new { State = READY }, this.Key(run), CancellationToken.None);
	#endregion
}
