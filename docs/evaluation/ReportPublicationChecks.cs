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
using System.Text;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Data.Sqlite;

using Zongsoft.Common;
using Zongsoft.Reporting.Definitions;

using Publisher = ReportPublisher;

var file = Path.Combine(Path.GetTempPath(), $"report-{Guid.NewGuid():N}.sqlite");

try
{
	var source = File.ReadAllBytes("core/test/Definitions/Examples/snapshotView.rptj");
	var next = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(source).Replace("snapshotView", "snapshotViewNext"));
	Ensure(!source.SequenceEqual(next));
	var store = new Repository(file);
	var publisher = new Publisher(store);
	var original = store.Save(source, 0);
	var first = new Publisher.Request(original, Guid.NewGuid());

	Ensure(typeof(Publisher.Change).IsSealed && typeof(Publisher.Change).GetConstructors().Length == 0);
	Ensure(typeof(Publisher.Result).GetConstructors().Length == 0);
	var invalid = await publisher.PublishAsync(new(original, Guid.NewGuid(), Checksum.Compute("SHA256", "wrong"u8)));
	Ensure(invalid.Status == Publisher.Status.Failed && invalid.Code == "ReportDependencyChanged" && !store.HasPublication);
	var a = await publisher.PublishAsync(first);
	Ensure(a.Succeeded && a.Receipt!.PublicationVersion == 1 && store.IsCurrent(source, 1));
	var digest = a.Receipt!.DependencyDigest;
	Ensure(digest.ToString() == "SHA256:BD81BE427987912D531169335A61EFD4BF2EEE993CC1A9D6DB5D1925027D5E72");
	Ensure((await publisher.PublishAsync(new(original, first.OperationId, digest))).Code == "ReportOperationConflict");
	Ensure((await publisher.PublishAsync(new(original, Guid.NewGuid()))).Code == "ReportPublicationChanged");
	Ensure(store.Find(first, "another-user") == null);
	Console.WriteLine("PASS 1  Restricted construction, approved digest, scoped receipt, stale publication");

	var corrupt = store.Save("{"u8.ToArray(), 1);
	var failure = await publisher.PublishAsync(new(corrupt, Guid.NewGuid()));
	Ensure(failure.Status == Publisher.Status.Failed && failure.Receipt == null && ReportDiagnostic.HasErrors(failure.Diagnostics));
	var b = store.Save(next, 2);
	var current = store.Save(next, 3);
	Ensure((await publisher.PublishAsync(new(b, Guid.NewGuid()))).Code == "ReportDraftChanged");
	Ensure(store.IsCurrent(source, 1) && store.Count == 1);
	Console.WriteLine("PASS 2  Reader diagnostics, overwriting a draft, same bytes with a new token");

	var second = new Publisher.Request(current, Guid.NewGuid(), digest);
	store.Fault = Fault.Rollback;
	var aborted = await publisher.PublishAsync(second);
	Ensure(aborted.Status == Publisher.Status.Aborted && aborted.Receipt == null && store.Find(second) == null);
	Ensure(store.Count == 1 && store.IsCurrent(source, 1));
	store.Fault = Fault.LostReply;
	var recovered = await publisher.PublishAsync(second);
	Ensure(recovered.Succeeded && recovered.Receipt!.PublicationVersion == 2 && store.IsCurrent(next, 2));
	Ensure(store.Count == 2 && store.HasOnly(next));
	var replay = await publisher.PublishAsync(first);
	Ensure(replay.Succeeded && replay.Receipt!.PublicationVersion == 1 && replay.Receipt.PublishedTime == a.Receipt.PublishedTime);
	Ensure(store.Count == 2 && store.IsCurrent(next, 2));
	Console.WriteLine("PASS 3  Atomic rollback, lost reply, only B retained, receipt for A cannot reinstate A");

	var third = new Publisher.Request(store.Save(next, 4), Guid.NewGuid());
	store.Fault = Fault.LookupUnavailable;
	var unknown = await publisher.PublishAsync(third);
	Ensure(unknown.Status == Publisher.Status.Undetermined && unknown.Receipt == null && store.IsCurrent(next, 3));
	Ensure(store.Find(third)!.PublicationVersion == 3 && store.Count == 3);
	var fourth = new Publisher.Request(store.Save(next, 5), Guid.NewGuid());
	store.Fault = Fault.NoEvidence;
	Ensure((await publisher.PublishAsync(fourth)).Status == Publisher.Status.Undetermined);
	Ensure(store.Find(fourth) == null && store.Count == 3 && store.IsCurrent(next, 3));
	Console.WriteLine("PASS 4  Unknown with a committed write and with no visible receipt, read-only verification");

	using var cancellation = new CancellationTokenSource();
	cancellation.Cancel();

	try
	{
		await publisher.PublishAsync(fourth, cancellation.Token);
		throw new InvalidOperationException();
	}
	catch(OperationCanceledException ex) when(ex.CancellationToken == cancellation.Token) { }

	using var late = new CancellationTokenSource();
	store.AfterCommit = () => { late.Cancel(); throw new IOException(); };
	var confirmed = await publisher.PublishAsync(fourth, late.Token);
	Ensure(late.IsCancellationRequested && confirmed.Succeeded && store.IsCurrent(next, 4));
	Ensure(store.Count == 4 && store.HasOnly(next));
	Console.WriteLine("PASS 5  Cancellation before work, cancellation and callback failure after commit");
	store.AfterCommit = null;
	var fifth = store.Save(next, 6);
	var (left, _) = await Publisher.Change.PrepareAsync(store, new(fifth, Guid.NewGuid()), default);
	var (right, _) = await Publisher.Change.PrepareAsync(store, new(fifth, Guid.NewGuid()), default);
	using var gate = new Barrier(2);
	var winners = await Task.WhenAll(Task.Run(() => Compete(left!)), Task.Run(() => Compete(right!)));
	var winner = winners.Single(value => value != null)!;
	Ensure(winner.PublicationVersion == 5 && store.Count == 5 && store.IsCurrent(next, 5));
	var replayChange = winner.Matches(left!.Request) ? left : right!;
	Ensure(store.Commit(replayChange, default).Matches(replayChange.Request) && store.Count == 5);
	var sixth = store.Save(next, 7);
	var (stale, _) = await Publisher.Change.PrepareAsync(store, new(sixth, Guid.NewGuid()), default);
	store.Save(source, 8);

	try
	{
		store.Commit(stale!, default);
		throw new InvalidOperationException();
	}
	catch(OperationException ex) when(ex.Reason == "ReportDraftChanged") { }

	Ensure(store.IsCurrent(next, 5) && store.Count == 5);

	try
	{
		Publisher.Receipt.Restore(first, 5, digest, winner.PublishedTime);
		throw new InvalidOperationException();
	}
	catch(InvalidDataException) { }

	Console.WriteLine("PASS 6  Competing writers, locked replay, edit after preparation, inconsistent receipt");

	Publisher.Receipt? Compete(Publisher.Change change)
	{
		Ensure(gate.SignalAndWait(TimeSpan.FromSeconds(10)));

		try
		{
			return store.Commit(change, default);
		}
		catch(OperationException ex) when(ex.Reason == "ReportPublicationChanged")
		{
			return null;
		}
	}
}
finally
{
	File.Delete(file);
}

static void Ensure(bool value)
{
	if(!value)
		throw new InvalidOperationException();
}

// 评审探针。只处理一个由宿主供数的样例，不实现通用编译器。
sealed class ReportPublisher(Repository repository)
{
	#region 发布操作
	public async ValueTask<Result> PublishAsync(Request request, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();

		try
		{
			if(repository.Find(request) is { } receipt)
				return Result.Success(request, receipt, []);

			var (change, diagnostics) = await Change.PrepareAsync(repository, request, cancellation);
			if(change == null)
				return Result.Failure(request, "ReportDefinitionInvalid", diagnostics);

			var stored = repository.Commit(change, cancellation);
			return Result.Success(request, stored, []);
		}
		catch(OperationException ex)
		{
			return Result.Failure(request, ex.Reason, []);
		}
	}
	#endregion

	#region 期望与请求
	public sealed class Draft(Guid workspaceId, string reportId, long version, Checksum digest)
	{
		public Guid WorkspaceId { get; } = workspaceId != Guid.Empty ? workspaceId : throw new ArgumentException(nameof(workspaceId));
		public string ReportId { get; } = !string.IsNullOrWhiteSpace(reportId) ? reportId : throw new ArgumentException(nameof(reportId));
		public long Version { get; } = version > 0 ? version : throw new ArgumentOutOfRangeException(nameof(version));
		public Checksum Digest { get; } = Validate(digest);

		public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}@{this.Version}";
	}

	public sealed class State(Draft draft, int publicationVersion)
	{
		public Draft Draft { get; } = draft ?? throw new ArgumentNullException(nameof(draft));
		public int PublicationVersion { get; } = publicationVersion >= 0 ? publicationVersion : throw new ArgumentOutOfRangeException(nameof(publicationVersion));

		public override string ToString() => $"{this.Draft}/{this.PublicationVersion}";
	}

	private static Checksum Validate(Checksum value) => value.Name == "SHA256" && value.Value.Length == 32 ?
		value : throw new ArgumentException(nameof(value));

	public sealed class Request(State expected, Guid operationId, Checksum? expectedDependencyDigest = null)
	{
		public State Expected { get; } = expected ?? throw new ArgumentNullException(nameof(expected));
		public Guid OperationId { get; } = operationId != Guid.Empty ? operationId : throw new ArgumentException(nameof(operationId));
		public Checksum? ExpectedDependencyDigest { get; } = expectedDependencyDigest.HasValue ? Validate(expectedDependencyDigest.Value) : null;

		public bool Matches(Request other) => this.OperationId == other.OperationId &&
			this.Expected.Draft.WorkspaceId == other.Expected.Draft.WorkspaceId && this.Expected.Draft.ReportId == other.Expected.Draft.ReportId &&
			this.Expected.Draft.Version == other.Expected.Draft.Version && this.Expected.Draft.Digest == other.Expected.Draft.Digest &&
			this.Expected.PublicationVersion == other.Expected.PublicationVersion && this.ExpectedDependencyDigest == other.ExpectedDependencyDigest;

		public override string ToString() => $"{this.OperationId:D} {this.Expected}";
	}
	#endregion

	#region 待提交变更
	public sealed class Change
	{
		private Change(Request request, ReportManifest manifest)
		{
			this.Request = request;
			this.Manifest = manifest;
		}

		public Request Request { get; }
		public ReportManifest Manifest { get; }

		internal static async ValueTask<(Change?, ImmutableArray<ReportDiagnostic>)> PrepareAsync(
			Repository repository, Request request, CancellationToken cancellation)
		{
			var expected = request.Expected;
			var bytes = repository.ReadDraft(expected.Draft);
			using var stream = new MemoryStream(bytes, false);
			var result = await ReportDefinitionReader.ReadAsync(stream, cancellation);

			if(!result.Succeeded)
				return (null, result.Diagnostics);

			if(result.Definition!.Datasets.Count != 1 || result.Definition.Datasets[0].Binding is not DatasetBinding.Supplied)
				throw new OperationException("ReportPublicationInvalid", null);

			// 第 65 稿的空依赖流。名称长度、编码号、依赖数和使用数均为大端 UInt32。
			var name = "Zongsoft.Reporting/Dependencies"u8;
			var buffer = new byte[name.Length + 16];
			BinaryPrimitives.WriteInt32BigEndian(buffer, name.Length);
			name.CopyTo(buffer.AsSpan(4));
			BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(4 + name.Length), 1);
			var digest = Checksum.Compute("SHA256", buffer);

			if(request.ExpectedDependencyDigest is { } approved && approved != digest)
				throw new OperationException("ReportDependencyChanged", null);

			var manifest = new ReportManifest(expected.Draft.WorkspaceId, expected.Draft.ReportId,
				checked(expected.PublicationVersion + 1), expected.Draft.Digest, digest);
			return (new Change(request, manifest), result.Diagnostics);
		}

		public override string ToString() => this.Request.ToString();
	}
	#endregion

	#region 回执与结果
	public sealed class Receipt
	{
		private readonly Request _request;
		private Receipt(Request request, int publicationVersion, Checksum dependencyDigest, DateTimeOffset publishedTime)
		{
			_request = request;
			this.PublicationVersion = publicationVersion;
			this.DependencyDigest = dependencyDigest;
			this.PublishedTime = publishedTime;
		}

		public Guid OperationId => _request.OperationId;
		public Guid WorkspaceId => _request.Expected.Draft.WorkspaceId;
		public string ReportId => _request.Expected.Draft.ReportId;
		public int PublicationVersion { get; }
		public Checksum DependencyDigest { get; }
		public DateTimeOffset PublishedTime { get; }

		public static Receipt Restore(Request original, int publicationVersion, Checksum dependencyDigest, DateTimeOffset publishedTime)
		{
			if(publicationVersion <= 0 || publicationVersion != checked(original.Expected.PublicationVersion + 1) ||
				dependencyDigest.Name != "SHA256" || dependencyDigest.Value.Length != 32 ||
				original.ExpectedDependencyDigest is { } expected && expected != dependencyDigest ||
				publishedTime == default || publishedTime.Offset != TimeSpan.Zero)
				throw new InvalidDataException();

			return new Receipt(original, publicationVersion, dependencyDigest, publishedTime);
		}

		public bool Matches(Request request) => _request.Matches(request);
		public override string ToString() => $"{this.OperationId:D} @{this.PublicationVersion}";
	}

	public enum Status { Failed, Committed, Aborted, Undetermined }

	public sealed class Result
	{
		private Result(Request request, Status status, Receipt? receipt, string? code, ImmutableArray<ReportDiagnostic> diagnostics)
		{
			this.Request = request;
			this.Status = status;
			this.Receipt = receipt;
			this.Code = code;
			this.Diagnostics = diagnostics;
		}

		public Request Request { get; }
		public Status Status { get; }
		public Receipt? Receipt { get; }
		public string? Code { get; }
		public ImmutableArray<ReportDiagnostic> Diagnostics { get; }
		public bool Succeeded => this.Receipt != null;

		internal static Result Success(Request request, Receipt receipt, ImmutableArray<ReportDiagnostic> diagnostics) =>
			receipt.Matches(request) && !ReportDiagnostic.HasErrors(diagnostics) ?
			new(request, Status.Committed, receipt, null, diagnostics) : throw new InvalidDataException();

		internal static Result Failure(Request request, string reason, ImmutableArray<ReportDiagnostic> diagnostics) =>
			new(request, reason switch
			{
				"ReportCommitAborted" => Status.Aborted,
				"ReportCommitUndetermined" => Status.Undetermined,
				_ => Status.Failed,
			}, null, reason, diagnostics);

		public override string ToString() => $"{this.Request.OperationId:D} {this.Status}";
	}
	#endregion
}

sealed class ReportManifest(Guid workspaceId, string reportId, int publicationVersion, Checksum definitionDigest, Checksum dependencyDigest)
{
	#region 公共属性
	public Guid WorkspaceId { get; } = workspaceId;
	public string ReportId { get; } = reportId;
	public int PublicationVersion { get; } = publicationVersion;
	public Checksum DefinitionDigest { get; } = definitionDigest;
	public Checksum DependencyDigest { get; } = dependencyDigest;
	#endregion
}

enum Fault { None, Rollback, LostReply, LookupUnavailable, NoEvidence }

// 每次独立核实都打开另一条非池化连接。只使用一张示例报表和两个测试身份。
sealed class Repository
{
	#region 构造与状态
	private readonly string _connection;
	private readonly Guid _workspace = Guid.NewGuid();
	private const string REPORT = "sales";
	private const string ACTOR = "author";

	public Repository(string file)
	{
		_connection = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString();
		using var db = this.Open();
		using var command = db.CreateCommand();
		command.CommandText = """
			CREATE TABLE Report(
				Workspace TEXT, Id TEXT, DraftVersion INTEGER, Digest BLOB, Body BLOB,
				PRIMARY KEY(Workspace, Id));
			CREATE TABLE Publication(
				Workspace TEXT, Id TEXT, PublicationVersion INTEGER, Digest BLOB, Body BLOB, Dependencies BLOB,
				PRIMARY KEY(Workspace, Id));
			CREATE TABLE Receipt(
				Workspace TEXT, Id TEXT, Actor TEXT, Operation TEXT, DraftVersion INTEGER, Digest BLOB,
				Previous INTEGER, Expected BLOB, Published INTEGER, Dependencies BLOB, Time INTEGER,
				PRIMARY KEY(Workspace, Id, Actor, Operation), CHECK(Published = Previous + 1));
			""";
		command.ExecuteNonQuery();
	}

	public Fault Fault { get; set; }
	public Action? AfterCommit { get; set; }
	public int Count => this.Number("SELECT COUNT(*) FROM Receipt");
	public bool HasPublication => this.Number("SELECT COUNT(*) FROM Publication") > 0;

	public bool IsCurrent(byte[] body, int version) => this.Number(
		"SELECT COUNT(*) FROM Publication WHERE Body=$body AND PublicationVersion=$version",
		("$body", body), ("$version", version)) == 1;

	public bool HasOnly(byte[] body) => this.Number("SELECT COUNT(*) FROM Publication") == 1 &&
		this.Number("SELECT COUNT(*) FROM Report") == 1 &&
		this.Number("SELECT COUNT(*) FROM Report WHERE Body=$body", ("$body", body)) == 1 &&
		this.Number("SELECT COUNT(*) FROM Publication WHERE Body=$body", ("$body", body)) == 1;
	#endregion

	#region 草稿
	public Publisher.State Save(byte[] body, long previous)
	{
		using var db = this.Open();
		using var tx = db.BeginTransaction(deferred: false);
		var digest = Checksum.Compute("SHA256", body);
		using var command = Command(db, tx, previous == 0 ?
			"INSERT INTO Report VALUES($w,$id,1,$digest,$body)" :
			"UPDATE Report SET Body=$body,Digest=$digest,DraftVersion=DraftVersion+1 WHERE Workspace=$w AND Id=$id AND DraftVersion=$previous",
			("$w", _workspace.ToString("N")), ("$id", REPORT), ("$body", body), ("$digest", digest.Value.ToArray()), ("$previous", previous));

		if(command.ExecuteNonQuery() != 1)
			throw new OperationException("ReportDraftChanged", null);

		var state = new Publisher.State(new Publisher.Draft(_workspace, REPORT, previous + 1, digest), this.Version(db, tx));
		tx.Commit();
		return state;
	}

	public byte[] ReadDraft(Publisher.Draft draft)
	{
		using var db = this.Open();
		return Read(db, null, draft);
	}

	private static byte[] Read(SqliteConnection db, SqliteTransaction? tx, Publisher.Draft draft)
	{
		using var command = Command(db, tx,
			"SELECT Body FROM Report WHERE Workspace=$w AND Id=$id AND DraftVersion=$v AND Digest=$d",
			("$w", draft.WorkspaceId.ToString("N")), ("$id", draft.ReportId), ("$v", draft.Version), ("$d", draft.Digest.Value.ToArray()));
		if(command.ExecuteScalar() is not byte[] body || !draft.Digest.Verify(body))
			throw new OperationException("ReportDraftChanged", null);

		return body;
	}
	#endregion

	#region 查证
	public Publisher.Receipt? Find(Publisher.Request request, string actor = ACTOR)
	{
		using var db = this.Open();
		return Find(db, null, request, actor);
	}

	private static Publisher.Receipt? Find(SqliteConnection db, SqliteTransaction? tx, Publisher.Request request, string actor)
	{
		using var command = Command(db, tx,
			"SELECT DraftVersion,Digest,Previous,Expected,Published,Dependencies,Time FROM Receipt WHERE Workspace=$w AND Id=$id AND Actor=$actor AND Operation=$op",
			("$w", request.Expected.Draft.WorkspaceId.ToString("N")), ("$id", request.Expected.Draft.ReportId), ("$actor", actor), ("$op", request.OperationId.ToString("N")));
		using var row = command.ExecuteReader();
		if(!row.Read())
			return null;

		var state = new Publisher.State(new Publisher.Draft(request.Expected.Draft.WorkspaceId, request.Expected.Draft.ReportId,
			row.GetInt64(0), new Checksum("SHA256", (byte[])row[1])), row.GetInt32(2));
		var original = new Publisher.Request(state, request.OperationId, row.IsDBNull(3) ? null : new Checksum("SHA256", (byte[])row[3]));
		var receipt = Publisher.Receipt.Restore(original, row.GetInt32(4), new Checksum("SHA256", (byte[])row[5]),
			DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(6)));

		if(!receipt.Matches(request))
			throw new OperationException("ReportOperationConflict", null);

		return receipt;
	}
	#endregion

	#region 提交
	public Publisher.Receipt Commit(Publisher.Change change, CancellationToken cancellation)
	{
		var fault = this.Fault;

		if(fault != Fault.None)
			this.Fault = Fault.None;

		try
		{
			return this.Apply(change, fault, cancellation);
		}
		catch(Exception error) when(error is IOException or SqliteException)
		{
			// 原事务与连接已释放。模拟独立查询不可用和未查到两种情况。
			try
			{
				if(fault == Fault.LookupUnavailable)
					throw new IOException();

				if(this.Find(change.Request) is { } recovered)
					return recovered;
			}
			catch(Exception recovery) when(recovery is IOException or SqliteException or InvalidDataException)
			{
				throw new OperationException("ReportCommitUndetermined", null, new AggregateException(error, recovery));
			}

			throw new OperationException("ReportCommitUndetermined", null, error);
		}
	}

	private Publisher.Receipt Apply(Publisher.Change change, Fault fault, CancellationToken cancellation)
	{
		using var db = this.Open();
		using var tx = db.BeginTransaction(deferred: false);
		var request = change.Request;

		if(Find(db, tx, request, ACTOR) is { } found)
			return found;

		var state = request.Expected;
		var manifest = change.Manifest;
		var body = Read(db, tx, state.Draft);

		if(this.Version(db, tx) != state.PublicationVersion)
			throw new OperationException("ReportPublicationChanged", null);
		if(manifest.WorkspaceId != state.Draft.WorkspaceId || manifest.ReportId != state.Draft.ReportId ||
			manifest.DefinitionDigest != state.Draft.Digest || manifest.PublicationVersion != checked(state.PublicationVersion + 1))
			throw new InvalidDataException();

		var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		using var command = Command(db, tx, """
			INSERT INTO Publication VALUES($w,$id,$new,$digest,$body,$deps)
			ON CONFLICT(Workspace,Id) DO UPDATE SET PublicationVersion=$new,Digest=$digest,Body=$body,Dependencies=$deps;
			INSERT INTO Receipt VALUES($w,$id,$actor,$op,$draft,$digest,$old,$expected,$new,$deps,$now);
			""", ("$w", state.Draft.WorkspaceId.ToString("N")), ("$id", state.Draft.ReportId), ("$actor", ACTOR),
			("$op", request.OperationId.ToString("N")), ("$draft", state.Draft.Version), ("$digest", state.Draft.Digest.Value.ToArray()),
			("$old", state.PublicationVersion), ("$expected", request.ExpectedDependencyDigest?.Value.ToArray()),
			("$new", manifest.PublicationVersion), ("$deps", manifest.DependencyDigest.Value.ToArray()), ("$body", body), ("$now", now));
		command.ExecuteNonQuery();
		var pending = Find(db, tx, request, ACTOR) ?? throw new InvalidDataException();
		cancellation.ThrowIfCancellationRequested();

		if(fault == Fault.Rollback)
		{
			tx.Rollback();
			throw new OperationException("ReportCommitAborted", null);
		}

		if(fault == Fault.NoEvidence)
			throw new IOException();

		tx.Commit();
		this.AfterCommit?.Invoke();
		if(fault is Fault.LostReply or Fault.LookupUnavailable)
			throw new IOException();

		return pending;
	}
	#endregion

	#region 辅助方法
	private SqliteConnection Open()
	{
		var db = new SqliteConnection(_connection);
		db.Open();
		return db;
	}

	private int Version(SqliteConnection db, SqliteTransaction tx)
	{
		using var command = Command(db, tx, "SELECT PublicationVersion FROM Publication WHERE Workspace=$w AND Id=$id",
			("$w", _workspace.ToString("N")), ("$id", REPORT));
		return System.Convert.ToInt32(command.ExecuteScalar());
	}

	private int Number(string sql, params (string Name, object? Value)[] parameters)
	{
		using var db = this.Open();
		using var command = Command(db, null, sql, parameters);
		return System.Convert.ToInt32(command.ExecuteScalar());
	}

	private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
	{
		var command = db.CreateCommand();
		command.Transaction = tx;
		command.CommandText = sql;

		foreach(var (name, value) in parameters)
			command.Parameters.AddWithValue(name, value ?? DBNull.Value);
		return command;
	}
	#endregion
}
