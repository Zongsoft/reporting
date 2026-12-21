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
#:package Microsoft.Data.Sqlite
#:property Nullable=enable

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Collections.Generic;
using System.Collections.Immutable;

using Microsoft.Data.Sqlite;

using Zongsoft.Common;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime;
using static ReportRunner;

#region 独立实验
var file = Path.Combine(Path.GetTempPath(), $"report-runner-{Guid.NewGuid():N}.db");

try
{
	await using var input = File.OpenRead("core/test/Definitions/Examples/stores.rptx");
	var definition = (await ReportDefinitionReader.ReadAsync(input)).Definition ?? throw new InvalidDataException();
	var db = new RunStore(file);
	db.Initialize();
	await VerifyAsync(db, definition);
}
finally
{
	File.Delete(file);
}
#endregion

#region 行为验证
static async Task VerifyAsync(RunStore db, ReportDefinition definition)
{
	var workspace = Guid.NewGuid();
	const string ID = "stores";
	IReportRunner runner = new ReportRunner(db, definition, "alice");
	IReportRunner other = new ReportRunner(db, definition, "bob");
	Ensure(typeof(IReportRunner).GetMethods().Length == 3);
	var values = new Dictionary<string, object?> { ["day"] = new DateOnly(2026, 12, 17) };
	var request = new Request(workspace, ID, values);
	values["day"] = null;
	var submitted = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await runner.SubmitAsync(request))));
	var key = submitted[0].Key;
	Ensure(submitted.All(item => item.Key.Equals(key) && item.PublicationVersion == 1 && item.State == State.Queued));
	await RejectAsync<ArgumentException>(async () => await runner.GetAsync(default));
	Ensure(await runner.GetAsync(new Key(Guid.NewGuid(), key.RunId)) == null);
	Ensure(await other.GetAsync(key) == null && await other.CancelAsync(key) == null);
	Ensure(db.Scan().Single().Equals(key));
	await RejectAsync<OperationCanceledException>(async () => await runner.CancelAsync(key, new CancellationToken(true)));
	Ensure((await runner.GetAsync(key))?.State == State.Queued);
	await RejectAsync<ArgumentException>(async () => await runner.SubmitAsync(new(workspace, ID, values)));
	await RejectAsync<OperationException>(async () => await runner.SubmitAsync(new(workspace, ID, operationId: request.OperationId)), "ReportOperationConflict");
	var defaults = new Request(workspace, ID);
	var plain = await runner.SubmitAsync(defaults);
	var explicitDay = new Dictionary<string, object?> { ["day"] = new DateOnly(2026, 12, 16) };
	await RejectAsync<OperationException>(async () => await runner.SubmitAsync(new(workspace, ID, explicitDay, defaults.OperationId)), "ReportOperationConflict");
	Ensure((await runner.CancelAsync(plain.Key))?.State == State.Cancelled && db.Acquire(plain.Key) == null);
	Ensure((await runner.CancelAsync(plain.Key))?.State == State.Cancelled);
	Console.WriteLine("PASS 1  Three operations, 8 concurrent submissions, isolation, missing/null/default, queued cancellation");

	var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => db.Acquire(key))));
	var first = claims.OfType<Lease>().Single();
	var wrong = new Lease(key, Guid.NewGuid(), first.Attempt, first.ExpiresAt, first.ExecutionTime, request, 1);
	Ensure(db.Renew(wrong, Stage.Fetching) == null && db.Complete(wrong, Completion.Fail("late")) == null);
	Ensure(first.Attempt == 1 && first.Request.Day == "2026-12-17" && submitted[0].State == State.Queued);
	db.Advance(4);
	var renewed = db.Renew(first, Stage.Fetching)!;
	Ensure(renewed.Id == first.Id && renewed.ExpiresAt > first.ExpiresAt);
	db.Advance(6);
	Ensure(db.Acquire(key) == null && db.Renew(renewed, Stage.Preparing) == null);
	db.Advance(4);
	Ensure(db.Scan().Contains(key));
	var next = db.Acquire(key)!;
	Ensure(next.Attempt == 2 && next.Id != first.Id && next.ExecutionTime == first.ExecutionTime);
	Ensure(db.Renew(first, Stage.Committing) == null && db.Complete(first, Completion.Fail("late")) == null);
	Ensure(db.Complete(first, Candidate(first)) == null && db.Snapshots == 0);
	Ensure((await runner.GetAsync(key))?.Attempt == 2);
	Console.WriteLine("PASS 2  8 claims, one owner, renewed expiry, takeover, stale renewal, failure and snapshot rejected");

	db.Publish();
	// 模拟两次调用均已读到 P1，其中一次受理成功，另一调用直到 P2 才进入提交事务。
	Ensure(db.Submit(request, "alice", 1).Key.Equals(key));
	var displaced = new Request(workspace, ID);
	await RejectAsync<OperationException>(() => Task.FromResult(db.Submit(displaced, "alice", 1)), "ReportPublicationChanged");
	Ensure(db.Find(displaced, "alice") == null);
	var repeated = await runner.SubmitAsync(request);
	Ensure(repeated.Key.Equals(key) && repeated.PublicationVersion == 1);
	Ensure(db.Renew(next, Stage.Fetching) == null);
	Ensure((await runner.GetAsync(key)) is { State: State.Failed, ErrorCode: "ReportPublicationChanged" });
	var queued = await runner.SubmitAsync(new(workspace, ID));
	Ensure(queued.PublicationVersion == 2);
	db.Publish();
	var obsolete = db.Acquire(queued.Key)!;
	Ensure(db.Renew(obsolete, Stage.Fetching) == null && (await runner.GetAsync(queued.Key))?.ErrorCode == "ReportPublicationChanged");
	Console.WriteLine("PASS 3  Submit rechecks duplicates before publication, rejects stale new intent and prevents silent upgrades");

	var admitted = await runner.SubmitAsync(new(workspace, ID));
	var lease = db.Renew(db.Acquire(admitted.Key)!, Stage.Fetching)!;
	db.Publish();
	lease = db.Renew(lease, Stage.Committing)!;
	await RejectAsync<InvalidDataException>(() => Task.FromResult(db.Complete(lease, Candidate(lease, db.Version))));
	var snapshot = Candidate(lease);
	_ = db.Complete(lease, snapshot);
	var recovered = await runner.GetAsync(lease.Key);
	Ensure(recovered is { State: State.Ready, PublicationVersion: 3 } && recovered.SnapshotId == snapshot.Snapshot!.SnapshotId);
	Ensure(db.Complete(lease, snapshot) == null && db.Snapshots == 1);
	Ensure((await runner.CancelAsync(lease.Key))?.State == State.Ready);
	Console.WriteLine("PASS 4  Admitted P3 finished after P4, wrong version rejected, ignored commit reply recovered by candidate id");

	var withdrawing = await runner.SubmitAsync(new(workspace, ID));
	var active = Prepare(withdrawing.Key);
	Ensure((await runner.CancelAsync(active.Key)) is { State: State.Running, CancellationRequested: true });
	Ensure(db.Renew(active, Stage.Committing) == null);
	Ensure(db.Complete(active, Candidate(active))?.State == State.Cancelled && db.Snapshots == 1);
	var stop = await runner.SubmitAsync(new(workspace, ID));
	var pending = db.Acquire(stop.Key)!;
	await RejectAsync<InvalidOperationException>(() => Task.FromResult(db.Complete(pending, Completion.Stopped())));
	await runner.CancelAsync(pending.Key);
	Ensure(db.Complete(pending, Completion.Stopped())?.State == State.Cancelled);
	var retried = await runner.SubmitAsync(new(workspace, ID));
	var previous = db.Acquire(retried.Key)!;
	Ensure(db.Complete(previous, Completion.Retry("Busy"))?.State == State.Queued && db.Acquire(retried.Key) == null);
	db.Advance(2);
	var retry = db.Acquire(retried.Key)!;
	Ensure(retry.Attempt == 2 && retry.ExecutionTime == previous.ExecutionTime);
	await runner.CancelAsync(retry.Key);
	db.Advance(10);
	Ensure(db.Scan().Contains(retry.Key) && db.Acquire(retry.Key) == null && (await runner.GetAsync(retry.Key))?.State == State.Cancelled);
	var exhausted = await runner.SubmitAsync(new(workspace, ID));

	for(int attempt = 1; attempt <= 3; attempt++)
	{
		var expired = db.Acquire(exhausted.Key)!;
		Ensure(expired.Attempt == attempt);
		db.Advance(10);
		Ensure(db.Renew(expired, Stage.Fetching) == null && db.Complete(expired, Completion.Retry("Busy")) == null);
	}

	Ensure(db.Acquire(exhausted.Key) == null);
	Ensure((await runner.GetAsync(exhausted.Key)) is { State: State.Failed, ErrorCode: "ReportAttemptsExhausted", Attempt: 3 });
	var abandoned = await runner.SubmitAsync(new(workspace, ID));
	db.Advance(100);
	Ensure(db.Scan().Contains(abandoned.Key) && db.Acquire(abandoned.Key) == null);
	Ensure((await runner.GetAsync(abandoned.Key)) is { State: State.TimedOut, ErrorCode: "ReportTimedOut" });
	Console.WriteLine("PASS 5  Cancellation blocks ready, retry delay, abandoned cancellation, attempt limit, queue timeout");

	var ready = 0;

	for(int i = 0; i < 24; i++)
	{
		var item = await runner.SubmitAsync(new(workspace, ID));
		var race = Prepare(item.Key);
		var completion = Candidate(race);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var cancel = Task.Run(async () => { await gate.Task; return await runner.CancelAsync(item.Key); });
		var commit = Task.Run(async () => { await gate.Task; return db.Complete(race, completion); });
		gate.SetResult();
		await Task.WhenAll(cancel, commit);
		var outcome = await runner.GetAsync(item.Key) ?? throw new InvalidDataException();

		if(outcome.State == State.Ready)
		{
			ready++;
			Ensure(outcome.SnapshotId == completion.Snapshot!.SnapshotId && cancel.Result?.State == State.Ready);
		}
		else
			Ensure(outcome.State == State.Cancelled && outcome.SnapshotId == null && cancel.Result?.CancellationRequested == true);

		Ensure(db.Snapshots == ready + 1 && commit.Result?.State == outcome.State);
	}

	Console.WriteLine($"PASS 6  24 cancel/commit races, ready={ready}, cancelled={24 - ready}, no orphan or duplicate visible snapshots");

	Lease Prepare(Key id)
	{
		var acquired = db.Acquire(id)!;
		var fetching = db.Renew(acquired, Stage.Fetching)!;
		return db.Renew(fetching, Stage.Committing)!;
	}

	Completion Candidate(Lease current, int? version = null) => Completion.Ready(new SnapshotManifest(
		current.Key.WorkspaceId, current.Key.RunId, Guid.NewGuid(), ID, version ?? current.PublicationVersion, [new("sales", definition.Datasets[0].Schema, 45)]));
}

static async Task RejectAsync<T>(Func<Task> callback, string? reason = null) where T : Exception
{
	try
	{
		await callback();
	}
	catch(T error) when(reason == null || error is OperationException operation && operation.Reason == reason)
	{
		return;
	}

	throw new InvalidOperationException();
}

static void Ensure(bool condition)
{
	if(!condition)
		throw new InvalidOperationException();
}
#endregion

#region 评审契约
internal interface IReportRunner
{
	ValueTask<Info> SubmitAsync(Request request, CancellationToken cancellation = default);
	ValueTask<Info?> GetAsync(Key key, CancellationToken cancellation = default);
	ValueTask<Info?> CancelAsync(Key key, CancellationToken cancellation = default);
}

// 仅验证门店日报的显式日期参数和一种调用主体。存储交互使用同步 SQLite 实验方法。
internal sealed class ReportRunner(RunStore store, ReportDefinition definition, string actor) : IReportRunner
{
	#region 公共入口
	public ValueTask<Info> SubmitAsync(Request request, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		var previous = store.Find(request, actor);

		if(previous != null)
			return ValueTask.FromResult(previous);

		var version = store.Version;
		_ = ParameterValues.Bind(definition.Parameters, request.Parameters);
		return ValueTask.FromResult(store.Submit(request, actor, version));
	}

	public ValueTask<Info?> GetAsync(Key key, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		key.Validate();
		return ValueTask.FromResult(store.Get(key, actor));
	}

	public ValueTask<Info?> CancelAsync(Key key, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		key.Validate();
		return ValueTask.FromResult(store.Cancel(key, actor));
	}
	#endregion

	#region 请求和视图
	public readonly struct Key(Guid workspaceId, Guid runId) : IEquatable<Key>
	{
		public Guid WorkspaceId { get; } = workspaceId;
		public Guid RunId { get; } = runId;
		public void Validate()
		{
			if(this.WorkspaceId == Guid.Empty || this.RunId == Guid.Empty)
				throw new ArgumentException(nameof(Key));
		}

		public static bool operator ==(Key left, Key right) => left.Equals(right);
		public static bool operator !=(Key left, Key right) => !left.Equals(right);
		public bool Equals(Key other) => this.WorkspaceId == other.WorkspaceId && this.RunId == other.RunId;
		public override bool Equals(object? obj) => obj is Key other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.RunId);
		public override string ToString() => $"{this.WorkspaceId:N}/{this.RunId:N}";
	}

	public sealed class Request
	{
		public Request(Guid workspaceId, string reportId, IReadOnlyDictionary<string, object?>? parameters = null, Guid? operationId = null)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
			this.WorkspaceId = workspaceId != Guid.Empty ? workspaceId : throw new ArgumentException(nameof(workspaceId));
			this.ReportId = reportId;
			this.OperationId = operationId ?? Guid.NewGuid();

			if(this.OperationId == Guid.Empty)
				throw new ArgumentException(nameof(operationId));

			var copy = ImmutableDictionary.CreateBuilder<string, object?>(StringComparer.Ordinal);

			if(parameters != null)
			{
				foreach(var pair in parameters)
				{
					if(pair.Key != "day" || pair.Value is not (null or DateOnly))
						throw new ArgumentException(nameof(parameters));

					copy.Add(pair.Key, pair.Value);
				}
			}

			this.Parameters = copy.ToImmutable();
		}

		public Guid WorkspaceId { get; }
		public string ReportId { get; }
		public Guid OperationId { get; }
		public IReadOnlyDictionary<string, object?> Parameters { get; }
		internal string Day => this.Parameters.TryGetValue("day", out var value) ?
			value is DateOnly day ? day.ToString("O", CultureInfo.InvariantCulture) : "null" : string.Empty;
		public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}";
	}

	public enum State { Queued, Running, Ready, Cancelled, TimedOut, Failed }
	public enum Stage { Preparing, Fetching, Calculating, Committing }

	public sealed class Info(Key key, string reportId, int version, State state, Stage? stage, int attempt, bool cancelling, Guid? snapshotId, string? error)
	{
		public Key Key { get; } = key;
		public string ReportId { get; } = reportId;
		public int PublicationVersion { get; } = version;
		public State State { get; } = state;
		public Stage? Stage { get; } = stage;
		public int Attempt { get; } = attempt;
		public bool CancellationRequested { get; } = cancelling;
		public Guid? SnapshotId { get; } = snapshotId;
		public string? ErrorCode { get; } = error;
		public override string ToString() => $"{this.Key} {this.State}";
	}
	#endregion

	#region 工作器
	public sealed class Lease(Key key, Guid id, int attempt, long expires, long executionTime, Request request, int version)
	{
		public Key Key { get; } = key;
		public Guid Id { get; } = id;
		public int Attempt { get; } = attempt;
		public long ExpiresAt { get; } = expires;
		public long ExecutionTime { get; } = executionTime;
		public Request Request { get; } = request;
		public int PublicationVersion { get; } = version;
		public override string ToString() => $"{this.Key} #{this.Attempt}";
	}

	public sealed class Completion
	{
		private Completion(SnapshotManifest? snapshot, string? error, bool retry)
		{
			this.Snapshot = snapshot;
			this.ErrorCode = error;
			this.Retryable = retry;
		}

		public SnapshotManifest? Snapshot { get; }
		public string? ErrorCode { get; }
		public bool Retryable { get; }
		public static Completion Ready(SnapshotManifest snapshot) => new(snapshot ?? throw new ArgumentNullException(nameof(snapshot)), null, false);
		public static Completion Stopped() => new(null, null, false);
		public static Completion Fail(string code) => new(null, code ?? throw new ArgumentNullException(nameof(code)), false);
		public static Completion Retry(string code) => new(null, code ?? throw new ArgumentNullException(nameof(code)), true);
	}
	#endregion
}
#endregion

// 独立 SQLite 夹具。按写事务串行比较和修改，使用可推进的存储时钟，不作为产品建库脚本。
internal sealed class RunStore(string file)
{
	#region 试验控制
	private readonly string _connection = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, ForeignKeys = true }.ToString();
	public int Version => this.Query(command => (int)Number(command, "SELECT Version FROM Catalog"));

	public void Initialize() => this.Write(command => Execute(command, """
		CREATE TABLE Catalog(Version INTEGER, Clock INTEGER);
		INSERT INTO Catalog VALUES(1, 1000);
		CREATE TABLE Runs(
			Workspace TEXT, Run TEXT, Actor TEXT, Operation TEXT, Report TEXT, Day TEXT, Version INTEGER,
			State TEXT DEFAULT 'Queued', Stage TEXT, Attempt INTEGER DEFAULT 0, Cancel INTEGER DEFAULT 0,
			Lease TEXT, Expires INTEGER, Started INTEGER, Due INTEGER DEFAULT 0, Deadline INTEGER,
			Snapshot TEXT, Error TEXT,
			PRIMARY KEY(Workspace, Run), UNIQUE(Workspace, Actor, Operation));
		CREATE TABLE Snapshots(
			Workspace TEXT, Run TEXT, Id TEXT, Attempt INTEGER, Version INTEGER,
			PRIMARY KEY(Workspace, Run), UNIQUE(Workspace, Id),
			FOREIGN KEY(Workspace, Run) REFERENCES Runs(Workspace, Run));
		"""));

	public void Publish() => this.Write(command => Execute(command, "UPDATE Catalog SET Version=Version+1"));
	public void Advance(int seconds) => this.Write(command => Execute(command, "UPDATE Catalog SET Clock=Clock+$d", ("$d", seconds)));
	public int Snapshots => this.Query(command => (int)Number(command, "SELECT COUNT(*) FROM Snapshots"));
	#endregion

	#region 受理与读取
	public Info? Find(Request request, string actor) => this.Query(command => Existing(command, request, actor));

	public Info Submit(Request request, string actor, int expected) => this.Write(command =>
	{
		var existing = Existing(command, request, actor);

		if(existing != null)
			return existing;

		if(Number(command, "SELECT Version FROM Catalog") != expected)
			throw new OperationException("ReportPublicationChanged", null);

		var key = new Key(request.WorkspaceId, Guid.NewGuid());
		Execute(command, """
			INSERT INTO Runs(Workspace, Run, Actor, Operation, Report, Day, Version, Deadline)
			SELECT $w,$r,$a,$op,$name,$day,Version,Clock+100 FROM Catalog
			""", ("$w", key.WorkspaceId), ("$r", key.RunId), ("$a", actor), ("$op", request.OperationId),
			("$name", request.ReportId), ("$day", request.Day));
		return Read(command, key)!;
	});

	public Info? Get(Key key, string actor) => this.Query(command => Read(command, key, actor));

	public Info? Cancel(Key key, string actor) => this.Write(command =>
	{
		Execute(command, """
			UPDATE Runs SET Cancel=CASE WHEN State='Running' THEN 1 ELSE 0 END,
				State=CASE WHEN State='Queued' THEN 'Cancelled' ELSE State END
			WHERE Workspace=$w AND Run=$r AND Actor=$a AND State IN ('Queued','Running')
			""", ("$w", key.WorkspaceId), ("$r", key.RunId), ("$a", actor));
		return Read(command, key, actor);
	});

	private static Info? Existing(SqliteCommand command, Request request, string actor)
	{
		Prepare(command, "SELECT Run,Report,Day FROM Runs WHERE Workspace=$w AND Actor=$a AND Operation=$op",
			("$w", request.WorkspaceId), ("$a", actor), ("$op", request.OperationId));
		Guid run;

		using(var reader = command.ExecuteReader())
		{
			if(!reader.Read())
				return null;

			if(reader.GetString(1) != request.ReportId || reader.GetString(2) != request.Day)
				throw new OperationException("ReportOperationConflict", null);

			run = reader.GetGuid(0);
		}

		return Read(command, new(request.WorkspaceId, run));
	}

	private static Info? Read(SqliteCommand command, Key key, string? actor = null)
	{
		Prepare(command, """
			SELECT Report,Version,State,Stage,Attempt,Cancel,Snapshot,Error FROM Runs
			WHERE Workspace=$w AND Run=$r AND ($a IS NULL OR Actor=$a)
			""", ("$w", key.WorkspaceId), ("$r", key.RunId), ("$a", actor));
		using var reader = command.ExecuteReader();
		return !reader.Read() ? null : new Info(key, reader.GetString(0), reader.GetInt32(1), Enum.Parse<State>(reader.GetString(2)),
			reader.IsDBNull(3) ? null : Enum.Parse<Stage>(reader.GetString(3)), reader.GetInt32(4), reader.GetBoolean(5),
			reader.IsDBNull(6) ? null : reader.GetGuid(6), reader.IsDBNull(7) ? null : reader.GetString(7));
	}
	#endregion

	#region 发现与领取
	public Key[] Scan() => this.Query(command =>
	{
		Prepare(command, """
			SELECT Workspace,Run FROM Runs,Catalog
			WHERE (State='Queued' AND (Due<=Clock OR Deadline<=Clock))
			   OR (State='Running' AND (Expires<=Clock OR Deadline<=Clock))
			ORDER BY Due,Workspace,Run LIMIT 128
			""");
		var result = new List<Key>();
		using var reader = command.ExecuteReader();

		while(reader.Read())
			result.Add(new(reader.GetGuid(0), reader.GetGuid(1)));

		return result.ToArray();
	});

	public Lease? Acquire(Key key) => this.Write<Lease?>(command =>
	{
		var now = Number(command, "SELECT Clock FROM Catalog");
		var current = Read(command, key);

		if(current == null || current.State is not (State.Queued or State.Running))
			return null;

		var expired = Number(command, """
			SELECT CASE WHEN Deadline<=$n THEN 2 WHEN State='Running' AND Expires>$n THEN 0
				WHEN State='Queued' AND Due>$n THEN 0 ELSE 1 END
			FROM Runs WHERE Workspace=$w AND Run=$r
			""", ("$n", now), ("$w", key.WorkspaceId), ("$r", key.RunId));

		if(expired == 0)
			return null;

		if(current.CancellationRequested || expired == 2 || current.Attempt >= 3)
		{
			if(current.CancellationRequested)
				Finish(command, key, State.Cancelled);
			else if(expired == 2)
				Finish(command, key, State.TimedOut, "ReportTimedOut");
			else
				Finish(command, key, State.Failed, "ReportAttemptsExhausted");
			return null;
		}

		var id = Guid.NewGuid();
		Execute(command, """
			UPDATE Runs SET State='Running',Stage='Preparing',Attempt=Attempt+1,Lease=$l,Expires=MIN($n+10,Deadline),
				Started=COALESCE(Started,$n),Error=NULL WHERE Workspace=$w AND Run=$r
			""", ("$l", id), ("$n", now), ("$w", key.WorkspaceId), ("$r", key.RunId));
		Prepare(command, "SELECT Operation,Day,Started,Expires FROM Runs WHERE Workspace=$w AND Run=$r", ("$w", key.WorkspaceId), ("$r", key.RunId));
		using var reader = command.ExecuteReader();
		reader.Read();
		var text = reader.GetString(1);
		var request = new Request(key.WorkspaceId, current.ReportId, text.Length == 0 ? null :
			new Dictionary<string, object?> { ["day"] = DateOnly.ParseExact(text, "O", CultureInfo.InvariantCulture) }, reader.GetGuid(0));
		return new(key, id, current.Attempt + 1, reader.GetInt64(3), reader.GetInt64(2), request, current.PublicationVersion);
	});
	#endregion

	#region 执行权与完成
	public Lease? Renew(Lease lease, Stage stage) => this.Write<Lease?>(command =>
	{
		var key = lease.Key;
		var now = Number(command, "SELECT Clock FROM Catalog");
		var current = Owned(command, lease, now);

		if(current == null || current.CancellationRequested || current.Stage > stage)
			return null;

		if(current.Stage == Stage.Preparing && stage != Stage.Preparing && Number(command, "SELECT Version FROM Catalog") != current.PublicationVersion)
		{
			Finish(command, key, State.Failed, "ReportPublicationChanged");
			return null;
		}

		Execute(command, "UPDATE Runs SET Stage=$stage,Expires=MIN($n+10,Deadline) WHERE Workspace=$w AND Run=$r",
			("$stage", stage.ToString()), ("$n", now), ("$w", key.WorkspaceId), ("$r", key.RunId));
		var expires = Number(command, "SELECT Expires FROM Runs WHERE Workspace=$w AND Run=$r", ("$w", key.WorkspaceId), ("$r", key.RunId));
		return new(key, lease.Id, lease.Attempt, expires, lease.ExecutionTime, lease.Request, current.PublicationVersion);
	});

	public Info? Complete(Lease lease, Completion completion) => this.Write<Info?>(command =>
	{
		var key = lease.Key;
		var now = Number(command, "SELECT Clock FROM Catalog");
		var current = Owned(command, lease, now);

		if(current == null)
			return null;

		if(current.CancellationRequested)
			return Finish(command, key, State.Cancelled);

		if(completion.Snapshot is { } snapshot)
		{
			if(current.Stage != Stage.Committing || snapshot.WorkspaceId != key.WorkspaceId || snapshot.RunId != key.RunId || snapshot.SnapshotId == Guid.Empty ||
				snapshot.ReportId != current.ReportId || snapshot.Revision != current.PublicationVersion ||
				snapshot.Results.Length != 1 || snapshot.Results[0].Name != "sales" || snapshot.Results[0].RowCount < 0)
				throw new InvalidDataException();

			Execute(command, """
				INSERT INTO Snapshots(Workspace,Run,Id,Attempt,Version) VALUES($w,$r,$id,$attempt,$p)
				""", ("$w", key.WorkspaceId), ("$r", key.RunId), ("$id", snapshot.SnapshotId),
				("$attempt", current.Attempt), ("$p", current.PublicationVersion));
			return Finish(command, key, State.Ready, snapshot: snapshot.SnapshotId);
		}

		if(completion.ErrorCode == null)
			throw new InvalidOperationException();

		return completion.Retryable && current.Attempt < 3 ?
			Finish(command, key, State.Queued, due: now + 2) :
			Finish(command, key, State.Failed, completion.ErrorCode);
	});

	private static Info? Owned(SqliteCommand command, Lease lease, long now)
	{
		var key = lease.Key;
		var valid = Number(command, """
			SELECT COUNT(*) FROM Runs WHERE Workspace=$w AND Run=$r AND State='Running'
				AND Attempt=$a AND Lease=$l AND Expires>$n AND Deadline>$n AND Version=$p
			""", ("$w", key.WorkspaceId), ("$r", key.RunId), ("$a", lease.Attempt), ("$l", lease.Id),
			("$n", now), ("$p", lease.PublicationVersion));
		return valid == 1 ? Read(command, key) : null;
	}

	private static Info Finish(SqliteCommand command, Key key, State state, string? error = null, Guid? snapshot = null, long due = 0)
	{
		Execute(command, """
			UPDATE Runs SET State=$state, Stage=NULL, Cancel=0, Lease=NULL, Expires=NULL, Snapshot=$snapshot, Error=$error, Due=$due
			WHERE Workspace=$w AND Run=$r
			""", ("$state", state.ToString()), ("$snapshot", snapshot), ("$error", error), ("$due", due), ("$w", key.WorkspaceId), ("$r", key.RunId));
		return Read(command, key)!;
	}
	#endregion

	#region SQLite 事务
	private T Query<T>(Func<SqliteCommand, T> operation) => this.Transact(operation, true);
	private T Write<T>(Func<SqliteCommand, T> operation) => this.Transact(operation, false);
	private T Transact<T>(Func<SqliteCommand, T> operation, bool deferred)
	{
		using var db = new SqliteConnection(_connection);
		db.Open();
		using var tx = db.BeginTransaction(deferred: deferred);
		using var command = db.CreateCommand();
		command.Transaction = tx;
		var value = operation(command);
		tx.Commit();
		return value;
	}

	private static void Prepare(SqliteCommand command, string sql, params (string Name, object? Value)[] parameters)
	{
		command.Parameters.Clear();
		command.CommandText = sql;

		foreach(var (name, value) in parameters)
			command.Parameters.AddWithValue(name, value ?? DBNull.Value);
	}

	private static long Number(SqliteCommand command, string sql, params (string Name, object? Value)[] parameters)
	{
		Prepare(command, sql, parameters);
		return (long)command.ExecuteScalar()!;
	}

	private static int Execute(SqliteCommand command, string sql, params (string Name, object? Value)[] parameters)
	{
		Prepare(command, sql, parameters);
		return command.ExecuteNonQuery();
	}
	#endregion
}
