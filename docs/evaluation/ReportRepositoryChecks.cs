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

using Microsoft.Data.Sqlite;

using Zongsoft.Common;
using Zongsoft.Data;
using Zongsoft.Data.Metadata.Profiles;
using Zongsoft.Data.SQLite;
using Zongsoft.Reporting;
using Zongsoft.Reporting.Definitions;
using static ReportPublisher;

#region 评审环境
var directory = DirectoryOfProbe();
var provider = args.Length == 1 && args[0] == "provider";

if(!provider && args.Length > 0 && args.Single() != "named")
{
	await ReadChecks.RunAsync(args.Single(), directory);
	return;
}

var file = Path.Combine(Path.GetTempPath(), $"publication-{Guid.NewGuid():N}.db");
var connection = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, ForeignKeys = true }.ToString();
var loader = new MetadataFileLoader(directory);
var mapping = new Mapping.LoaderCollection(loader).GetMapping();

try
{
	await ExecuteAsync(await File.ReadAllTextAsync(Path.Combine(directory, "publication.sqlite.sql")));
	ReadTrace? trace = null;

	if(provider)
		trace = ReadTrace.Register(SQLiteDriver.Instance);
	else
		DataEnvironment.Drivers.Add(SQLiteDriver.Instance);

	var settings = Zongsoft.Data.SQLite.Configuration.SQLiteConnectionSettingsDriver.Instance.GetSettings("PublicationProbe",
		$"DataSource={file};Pooling=false;PRAGMA:foreign_keys=ON;Default Timeout=10");
	var data = DataAccessorProvider.Instance.GetAccessor("PublicationProbe", new DataAccessOptions([settings], mapping: mapping));
	await using var owner = (IAsyncDisposable)data;
	using var store = new ReportRepository(data, connection, "author") { UseBaseline = args.Length == 0 };
	using var other = new ReportRepository(data, connection, "another");

	if(provider)
		await ProviderChecks.RunAsync(data, store, trace!);
	else
		await CheckAsync(store, other);
}
finally
{
	File.Delete(file);
}

static string DirectoryOfProbe([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
	Path.Combine(Path.GetDirectoryName(file)!, "publication");

async Task ExecuteAsync(string sql)
{
	await using var db = new SqliteConnection(connection);
	await db.OpenAsync();
	await using var command = db.CreateCommand();
	command.CommandText = sql;
	await command.ExecuteNonQueryAsync();
}
#endregion

#region 验证
async Task CheckAsync(ReportRepository store, IReportRepository other)
{
	IReportRepository repository = store;
	var workspace = Guid.NewGuid();
	const string ID = "daily";
	var json = new FileReportDescriptor(Path.GetFullPath("core/test/Definitions/Examples/snapshotView.rptj"));
	var xml = new FileReportDescriptor(Path.GetFullPath("core/test/Definitions/Examples/stores.rptx"));
	Ensure(typeof(IReportRepository).GetMethods().Length == 5);
	Ensure(await repository.GetDraftAsync(workspace, ID) == null);
	var state = await repository.SaveAsync(workspace, ID, 0, json);
	var draft = await repository.GetDraftAsync(workspace, ID) ?? throw new InvalidDataException();
	Ensure(state.PublicationVersion == 0 && draft.State.PublicationVersion == 0 && draft.State.DraftVersion == 1);
	Ensure(await repository.GetPublicationAsync(workspace, ID) == null && store.BodyReads == 0);
	Ensure(await repository.GetDraftAsync(Guid.NewGuid(), ID) == null);
	Ensure((await ReportDefinitionReader.ReadAsync(draft)).Definition?.Name == "snapshotView");
	Ensure(store.BodyReads == 1);
	Console.WriteLine("PASS 1  Five methods, absent rows, D=1/P=0, isolated K, state-only lookup opens no file");

	var old = new Request(state, Guid.NewGuid());
	state = await repository.SaveAsync(workspace, ID, 1, json);
	await RejectAsync<OperationException>(async () => await Change.PrepareAsync(repository, old), "ReportDraftChanged");
	Ensure(store.BodyReads == 1);
	await RejectAsync<OperationException>(async () => await draft.OpenAsync(), "ReportDraftChanged");
	var first = new Request(state, Guid.NewGuid());
	var prepared = await Change.PrepareAsync(repository, first);
	Ensure(prepared.Manifest.DependencyDigest.ToString() == "SHA256:BD81BE427987912D531169335A61EFD4BF2EEE993CC1A9D6DB5D1925027D5E72");
	var firstReceipt = await repository.CommitAsync(prepared);
	Ensure(firstReceipt.PublicationVersion == 1);
	var before = store.BodyReads;
	var headerReads = store.MetadataReads;
	var a = await repository.GetPublicationAsync(workspace, ID) ?? throw new InvalidDataException();
	Ensure(a.Manifest.PublicationVersion == 1 && a.Manifest.Uses.Length == 0);
	Ensure(store.BodyReads == before && store.MetadataReads == headerReads + (store.UseBaseline ? 4 : 1));
	Console.WriteLine($"PASS 2  Same-byte edit invalidates an old D, publication metadata reads={store.MetadataReads - headerReads}, body reads=0");

	await using var opened = await a.OpenAsync();
	var fresh = await repository.GetDraftAsync(workspace, ID) ?? throw new InvalidDataException();
	var second = new Request(fresh.State, Guid.NewGuid());
	await repository.CommitAsync(await Change.PrepareAsync(repository, second));
	await RejectAsync<OperationException>(async () => await a.OpenAsync(), "ReportPublicationChanged");
	Ensure((await ReportDefinitionReader.ReadAsync(opened)).Definition?.Name == "snapshotView");
	Ensure((await ReportDefinitionReader.ReadAsync(fresh)).Succeeded);
	await RejectAsync<OperationException>(async () => await Change.PrepareAsync(repository, new(fresh.State, Guid.NewGuid())), "ReportPublicationChanged");
	Console.WriteLine("PASS 3  Same bytes, new P. Unopened old descriptor rejected, opened stream intact, unchanged draft readable");

	var b = await repository.GetPublicationAsync(workspace, ID) ?? throw new InvalidDataException();
	var third = new Request(await repository.SaveAsync(workspace, ID, 2, xml), Guid.NewGuid());
	var change = await Change.PrepareAsync(repository, third);
	Ensure((await ReportDefinitionReader.ReadAsync(b)).Definition?.Name == "snapshotView");
	store.OnHeader = async () => { store.OnHeader = null; await repository.CommitAsync(change); };
	await RejectAsync<OperationException>(async () => await store.ReadBaselineAsync(workspace, ID), "ReportPublicationChanged");
	var c = await repository.GetPublicationAsync(workspace, ID) ?? throw new InvalidDataException();
	Ensure(c.Manifest.PublicationVersion == 3 && c.Manifest.Dependencies.Single().Identity.Id == "S42");
	Ensure(c.Manifest.Uses.Single().Path.Single() == "sales" && c.Manifest.DependencyDigest == change.Manifest.DependencyDigest);
	Ensure((await ReportDefinitionReader.ReadAsync(c)).Definition?.Name == "stores");
	Ensure(await repository.GetPublicationAsync(Guid.NewGuid(), ID) == null);
	Console.WriteLine("PASS 4  Change between header and dependency reads rejected, XML and full S42 use restored");

	await using var left = await c.OpenAsync();
	await using var right = await c.OpenAsync();
	Ensure(!left.CanWrite && left.ReadByte() >= 0 && right.Position == 0);
	store.AllowOpen = false;
	await RejectAsync<UnauthorizedAccessException>(async () => await c.OpenAsync());
	store.AllowOpen = true;
	await RejectAsync<OperationCanceledException>(async () => await c.OpenAsync(new CancellationToken(true)));
	before = store.BodyReads;
	Ensure((await repository.FindAsync(first))?.PublicationVersion == 1 && await other.FindAsync(first) == null);
	Ensure((await repository.CommitAsync(prepared)).PublicationVersion == 1 && store.BodyReads == before);
	await RejectAsync<OperationException>(async () => await repository.FindAsync(new(third.Expected, first.OperationId)), "ReportOperationConflict");
	Console.WriteLine("PASS 5  Independent streams, revocation and cancellation, original receipt, duplicate and conflicting intent");

	var current = await repository.GetDraftAsync(workspace, ID) ?? throw new InvalidDataException();
	await DescriptorChecks.VerifyAsync(current, c, third.Expected);
	var copy = await repository.SaveAsync(workspace, "copy", 0, current);
	Ensure(copy.ReportId == "copy" && copy.DraftVersion == 1 && copy.PublicationVersion == 0);
	Ensure(copy.DraftDigest == current.State.DraftDigest && !copy.HasSameDraft(current.State));
	Ensure(await repository.GetPublicationAsync(workspace, "copy") == null);
	await RejectAsync<ArgumentException>(() => Task.FromResult(new State(Guid.Empty, ID, 1, copy.DraftDigest, 0)));
	await RejectAsync<ArgumentException>(() => Task.FromResult(new State(workspace, " ", 1, copy.DraftDigest, 0)));
	await RejectAsync<ArgumentException>(() => Task.FromResult(new State(workspace, ID, 1, default, 0)));
	await RejectAsync<ArgumentOutOfRangeException>(() => Task.FromResult(new State(workspace, ID, 0, copy.DraftDigest, 0)));
	await RejectAsync<ArgumentOutOfRangeException>(() => Task.FromResult(new State(workspace, ID, 1, copy.DraftDigest, -1)));
	Console.WriteLine("PASS state: importing a draft uses the target key and fresh conditions; invalid inputs rejected");

	await ExecuteAsync("UPDATE Reporting_ReportDependencyUse SET Path=X'000000010000000577726F6E67'");
	await RejectAsync<InvalidDataException>(async () => await repository.GetPublicationAsync(workspace, ID));
	await ExecuteAsync("UPDATE Reporting_ReportDependencyUse SET Path=X'000000010000000573616C6573'; UPDATE Reporting_ReportPublication SET Content=X'7B7D'");
	await RejectAsync<InvalidDataException>(async () => await c.OpenAsync());
	Console.WriteLine("PASS 6  Altered dependency use and corrupt body rejected");

	// 将正文替换为求值必然溢出的列。即使没有调用 OpenAsync，若投影偷读了正文，这两次查询仍会失败。
	await ExecuteAsync("""
		ALTER TABLE Reporting_Report RENAME TO RawReport;
		ALTER TABLE Reporting_ReportPublication RENAME TO RawPublication;
		CREATE VIEW Reporting_Report AS SELECT WorkspaceId,ReportId,DraftVersion,DraftDigest,DraftFormat,
			abs(-9223372036854775808) AS DraftContent FROM RawReport;
		CREATE VIEW Reporting_ReportPublication AS SELECT WorkspaceId,ReportId,PublicationVersion,DefinitionDigest,
			DependencyDigest,EngineVersion,Format,abs(-9223372036854775808) AS Content FROM RawPublication;
		""");
	await RejectAsync<SqliteException>(() => ExecuteAsync("SELECT DraftContent FROM Reporting_Report"));
	await RejectAsync<SqliteException>(() => ExecuteAsync("SELECT Content FROM Reporting_ReportPublication"));
	Ensure((await repository.GetDraftAsync(workspace, ID))?.State.PublicationVersion == 3);
	Ensure((await repository.GetPublicationAsync(workspace, ID))?.Manifest.Uses.Single().Path.Single() == "sales");
	store.Dispose();
	await RejectAsync<ObjectDisposedException>(async () => await c.OpenAsync());
	Console.WriteLine("PASS 7  Both projections skip unreadable body columns, descriptor expires with repository");

	var query = new ReportManifest.Key(ReportManifest.Kind.Query, "S42");
	var function = new ReportManifest.Key(ReportManifest.Kind.Function, "sales/" + (char)0x5408 + (char)0x8BA1, 3);
	var one = new ReportManifest.Dependency(query, Checksum.Compute("SHA256", "abc"u8));
	var two = new ReportManifest.Dependency(function, Checksum.Compute("SHA256", "xyz"u8));
	var target = new ReportManifest.Use(["targets"], query);
	var total = new ReportManifest.Use(["total"], function);
	var expected = Checksum.Parse("SHA256:352232D2383E0306F3990E0E91FD9C936997DF3E74FF8F1B2239C0556FE41D70");
	var vector = ReportManifest.Restore(workspace, ID, 1, "E1", state.DraftDigest, expected, [two, one], [target, total]);
	Ensure(vector.DependencyDigest == expected);
	await RejectAsync<InvalidDataException>(() => Task.FromResult(ReportManifest.Create(state, [one, one], [target])));
	await RejectAsync<InvalidDataException>(() => Task.FromResult(ReportManifest.Create(state, [one, two], [target])));
	await RejectAsync<InvalidDataException>(() => Task.FromResult(ReportManifest.Create(state, [one], [target, target])));
	await RejectAsync<InvalidDataException>(() => Task.FromResult(ReportManifest.Create(state, [one], [total])));
	await RejectAsync<InvalidDataException>(() => Task.FromResult(ReportManifest.Restore(workspace, ID, 1, "E1",
		state.DraftDigest, expected, [one, two], [new(["changed"], query), total])));
	Console.WriteLine("PASS 8  Canonical vector, duplicate identity, unused dependency, duplicate path, missing target, altered binding");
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

static void Ensure(bool value)
{
	if(!value)
		throw new InvalidOperationException();
}
#endregion
