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
using Zongsoft.Reporting;
using static ReportPublisher;

// 只为读契约准备单稿数据。写入用短 SQLite 事务，故障恢复和通知另见第 74 稿。
internal sealed partial class ReportRepository
{
	#region 保存
	public async ValueTask<State> SaveAsync(Guid workspaceId, string reportId, long expectedDraftVersion,
		IReportDescriptor source, CancellationToken cancellation = default)
	{
		this.Check(cancellation);
		var body = new byte[1024 * 1024 + 1];
		int size;

		await using(var input = await source.OpenAsync(cancellation))
			size = await input.ReadAtLeastAsync(body, body.Length, false, cancellation);

		if(size == 0 || size == body.Length)
			throw new InvalidDataException();

		Array.Resize(ref body, size);
		var digest = Checksum.Compute("SHA256", body);
		using var db = this.Open();
		using var tx = db.BeginTransaction(deferred: false);
		var state = new State(workspaceId, reportId, checked(expectedDraftVersion + 1), digest, Version(db, tx, workspaceId, reportId));
		using var command = Command(db, tx, state, expectedDraftVersion == 0 ?
			"INSERT INTO Reporting_Report VALUES($w,$id,$d,$hash,$format,$body) ON CONFLICT DO NOTHING" :
			"UPDATE Reporting_Report SET DraftVersion=$d,DraftDigest=$hash,DraftFormat=$format,DraftContent=$body WHERE WorkspaceId=$w AND ReportId=$id AND DraftVersion=$previous");
		command.Parameters.AddWithValue("$previous", expectedDraftVersion);
		command.Parameters.AddWithValue("$format", source.Type);
		command.Parameters.AddWithValue("$body", body);

		if(command.ExecuteNonQuery() != 1)
			throw new OperationException("ReportDraftChanged", null);

		cancellation.ThrowIfCancellationRequested();
		tx.Commit();
		return state;
	}
	#endregion

	#region 核实
	public ValueTask<Receipt?> FindAsync(Request request, CancellationToken cancellation = default)
	{
		this.Check(cancellation);
		using var db = this.Open();
		return ValueTask.FromResult(this.Find(db, null, request));
	}

	private Receipt? Find(SqliteConnection db, SqliteTransaction? tx, Request request)
	{
		var expected = request.Expected;
		using var command = Command(db, tx, expected, """
			SELECT DraftVersion,DraftDigest,ExpectedPublicationVersion,ExpectedDependencyDigest,PublicationVersion,DependencyDigest,PublishedTime
			FROM Reporting_ReportReceipt WHERE WorkspaceId=$w AND ReportId=$id AND ActorId=$actor AND OperationId=$op
			""");
		command.Parameters.AddWithValue("$actor", actorId);
		command.Parameters.AddWithValue("$op", request.OperationId.ToString("N"));
		using var row = command.ExecuteReader();

		if(!row.Read())
			return null;

		var state = new State(expected.WorkspaceId, expected.ReportId,
			row.GetInt64(0), new Checksum("SHA256", (byte[])row[1]), row.GetInt32(2));
		var original = new Request(state, request.OperationId, row.IsDBNull(3) ? null : new Checksum("SHA256", (byte[])row[3]));
		var receipt = Receipt.Restore(original, row.GetInt32(4), new Checksum("SHA256", (byte[])row[5]),
			DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(6)));

		if(!receipt.Matches(request))
			throw new OperationException("ReportOperationConflict", null);

		return receipt;
	}
	#endregion

	#region 提交
	public ValueTask<Receipt> CommitAsync(Change change, CancellationToken cancellation = default)
	{
		this.Check(cancellation);
		using var db = this.Open();
		using var tx = db.BeginTransaction(deferred: false);
		var request = change.Request;

		if(this.Find(db, tx, request) is { } receipt)
			return ValueTask.FromResult(receipt);

		var expected = request.Expected;
		var manifest = change.Manifest;
		var previous = Version(db, tx, expected.WorkspaceId, expected.ReportId);

		if(previous != request.Expected.PublicationVersion)
			throw new OperationException("ReportPublicationChanged", null);

		if(manifest.WorkspaceId != expected.WorkspaceId || manifest.ReportId != expected.ReportId ||
			manifest.PublicationVersion != checked(previous + 1) || manifest.DefinitionDigest != expected.DraftDigest)
			throw new InvalidDataException();

		using var publish = Command(db, tx, expected, """
			INSERT INTO Reporting_ReportPublication
			SELECT WorkspaceId,ReportId,$p,DraftDigest,$deps,$engine,DraftFormat,DraftContent
			FROM Reporting_Report WHERE WorkspaceId=$w AND ReportId=$id AND DraftVersion=$d AND DraftDigest=$hash
			ON CONFLICT(WorkspaceId, ReportId) DO UPDATE SET
				PublicationVersion=$p,DefinitionDigest=$hash,DependencyDigest=$deps,EngineVersion=$engine,
				Format=excluded.Format,Content=excluded.Content WHERE PublicationVersion=$previous
			""");
		publish.Parameters.AddWithValue("$p", manifest.PublicationVersion);
		publish.Parameters.AddWithValue("$deps", manifest.DependencyDigest.Value.ToArray());
		publish.Parameters.AddWithValue("$engine", manifest.EngineVersion);
		publish.Parameters.AddWithValue("$previous", previous);

		if(publish.ExecuteNonQuery() != 1)
			throw new OperationException("ReportDraftChanged", null);

		using var clear = Command(db, tx, expected, """
			DELETE FROM Reporting_ReportDependencyUse WHERE WorkspaceId=$w AND ReportId=$id;
			DELETE FROM Reporting_ReportDependency WHERE WorkspaceId=$w AND ReportId=$id;
			""");
		clear.ExecuteNonQuery();

		foreach(var item in manifest.Dependencies)
		{
			using var command = Command(db, tx, expected, "INSERT INTO Reporting_ReportDependency VALUES($w,$id,$kind,$key,$revision,$digest)");
			command.Parameters.AddWithValue("$kind", (short)item.Identity.Kind);
			command.Parameters.AddWithValue("$key", item.Identity.Id);
			command.Parameters.AddWithValue("$revision", item.Identity.Revision ?? 0);
			command.Parameters.AddWithValue("$digest", item.Digest.Value.ToArray());
			command.ExecuteNonQuery();
		}

		for(int i = 0; i < manifest.Uses.Length; i++)
		{
			var use = manifest.Uses[i];
			using var command = Command(db, tx, expected, "INSERT INTO Reporting_ReportDependencyUse VALUES($w,$id,$index,$kind,$key,$revision,$path,$pathHash)");
			command.Parameters.AddWithValue("$index", i);
			var path = EncodePath(use.Path);
			command.Parameters.AddWithValue("$kind", (short)use.Target.Kind);
			command.Parameters.AddWithValue("$key", use.Target.Id);
			command.Parameters.AddWithValue("$revision", use.Target.Revision ?? 0);
			command.Parameters.AddWithValue("$path", path);
			command.Parameters.AddWithValue("$pathHash", System.Security.Cryptography.SHA256.HashData(path));
			command.ExecuteNonQuery();
		}

		using var save = Command(db, tx, expected, "INSERT INTO Reporting_ReportReceipt VALUES($w,$id,$actor,$op,$d,$hash,$previous,$expected,$p,$deps,$time)");
		save.Parameters.AddWithValue("$actor", actorId);
		save.Parameters.AddWithValue("$op", request.OperationId.ToString("N"));
		save.Parameters.AddWithValue("$previous", previous);
		save.Parameters.AddWithValue("$expected", (object?)request.ExpectedDependencyDigest?.Value.ToArray() ?? DBNull.Value);
		save.Parameters.AddWithValue("$p", manifest.PublicationVersion);
		save.Parameters.AddWithValue("$deps", manifest.DependencyDigest.Value.ToArray());
		save.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
		save.ExecuteNonQuery();
		var pending = this.Find(db, tx, request) ?? throw new InvalidDataException();
		cancellation.ThrowIfCancellationRequested();
		tx.Commit();
		return ValueTask.FromResult(pending);
	}
	#endregion

	#region 辅助方法
	private SqliteConnection Open()
	{
		var db = new SqliteConnection(connection);
		db.Open();
		return db;
	}

	private static int Version(SqliteConnection db, SqliteTransaction tx, Guid workspaceId, string reportId)
	{
		using var command = Command(db, tx, workspaceId, reportId, "SELECT PublicationVersion FROM Reporting_ReportPublication WHERE WorkspaceId=$w AND ReportId=$id");
		return System.Convert.ToInt32(command.ExecuteScalar());
	}

	private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, State state, string sql)
	{
		var command = Command(db, tx, state.WorkspaceId, state.ReportId, sql);
		command.Parameters.AddWithValue("$d", state.DraftVersion);
		command.Parameters.AddWithValue("$hash", state.DraftDigest.Value.ToArray());
		return command;
	}

	private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, Guid workspaceId, string reportId, string sql)
	{
		var command = db.CreateCommand();
		command.Transaction = tx;
		command.CommandText = sql;
		command.Parameters.AddWithValue("$w", workspaceId.ToString("N"));
		command.Parameters.AddWithValue("$id", reportId);
		return command;
	}
	#endregion
}
