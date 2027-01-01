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
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;

using Zongsoft.Common;
using Zongsoft.Data;
using Zongsoft.Data.Metadata.Profiles;
using Zongsoft.Data.MySql;
using Zongsoft.Data.PostgreSql;
using Zongsoft.Data.SQLite;

internal static class ReadChecks
{
	#region 隔离环境
	public static async Task RunAsync(string dialect, string directory)
	{
		const string NAME = "ReadReview";
		var file = Path.Combine(Path.GetTempPath(), $"repository-{Guid.NewGuid():N}.db");
		var loader = new MetadataFileLoader(directory);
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

			await using DbConnection connection = dialect switch
			{
				"sqlite" => new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"),
				"mysql" => new MySqlConnector.MySqlConnection($"Server=127.0.0.1;Port={port};Database=catalog;User ID=review;Password={credential};AllowPublicKeyRetrieval=true;Pooling=false"),
				_ => new Npgsql.NpgsqlConnection($"Host=127.0.0.1;Port={port};Database=catalog;Username=review;Password={credential};Pooling=false"),
			};
			await connection.OpenAsync(token);

			{
				await using var ddl = connection.CreateCommand();
				ddl.CommandText = await File.ReadAllTextAsync(Path.Combine(directory, $"publication.{dialect}.sql"), token);
				await ddl.ExecuteNonQueryAsync(token);
				Console.WriteLine($"{dialect} {connection.ServerVersion}");
			}

			Zongsoft.Configuration.IConnectionSettings settings;
			ReadTrace trace;

			if(dialect == "sqlite")
			{
				trace = ReadTrace.Register(SQLiteDriver.Instance);
				settings = Zongsoft.Data.SQLite.Configuration.SQLiteConnectionSettingsDriver.Instance.GetSettings(NAME, source);
			}
			else if(dialect == "mysql")
			{
				trace = ReadTrace.Register(MySqlDriver.Instance);
				settings = Zongsoft.Data.MySql.Configuration.MySqlConnectionSettingsDriver.Instance.GetSettings(NAME, source);
			}
			else
			{
				trace = ReadTrace.Register(PostgreSqlDriver.Instance);
				settings = Zongsoft.Data.PostgreSql.Configuration.PostgreSqlConnectionSettingsDriver.Instance.GetSettings(NAME, source);
			}

			var access = DataAccessorProvider.Instance.GetAccessor(NAME, new DataAccessOptions([settings], mapping: mapping));
			await using var owner = (IAsyncDisposable)access;
			using var repository = new ReportRepository(access, string.Empty, "reader");
			await VerifyAsync(repository, trace, new Fixture(connection, dialect));
		}
		finally
		{
			if(dialect == "sqlite")
				File.Delete(file);
		}
	}
	#endregion

	#region 读取与交错验证
	private static async Task VerifyAsync(ReportRepository repository, ReadTrace trace, Fixture db)
	{
		var key = db.Workspace;
		const string ID = Fixture.REPORT;
		var first = await db.PublishAsync(1, 7);
		Ensure((await repository.GetDraftAsync(key, ID))?.State.PublicationVersion == 1);
		Count("draft", 1);
		Ensure((await repository.ReadBaselineAsync(key, ID))?.Manifest.DependencyDigest == first.DependencyDigest);
		Count("double-header", 4);
		Ensure((await repository.ReadAssociationsAsync(key, ID))?.Manifest.DependencyDigest == first.DependencyDigest);
		Count("associations", 3);
		Ensure((await repository.ReadJoinedAsync(key, ID))?.Manifest.DependencyDigest == first.DependencyDigest);
		Count("header + uses joined to dependency", 2);
		var descriptor = await repository.GetPublicationAsync(key, ID) ?? throw new InvalidDataException();
		Ensure(descriptor.Manifest.DependencyDigest == first.DependencyDigest && descriptor.Manifest.Uses.Length == 4);
		Count("manifest", 1);
		await using var opened = await descriptor.OpenAsync();
		Count("content", 1, true);
		Ensure(await repository.GetPublicationAsync(Guid.NewGuid(), ID) == null);
		Count("missing", 1);

		repository.OnHeader = async () =>
		{
			repository.OnHeader = null;
			await db.PublishAsync(2, 7);
		};
		await RejectAsync<OperationException>(async () => await repository.ReadBaselineAsync(key, ID));
		Count("double-header race", 4);
		await RejectAsync<OperationException>(async () => await descriptor.OpenAsync());
		Count("stale P, same bytes and dependencies", 1, true);
		var buffer = new byte[Fixture.Content.Length];
		await opened.ReadExactlyAsync(buffer);
		Ensure(buffer.SequenceEqual(Fixture.Content));

		repository.OnHeader = async () =>
		{
			repository.OnHeader = null;
			await db.PublishAsync(3, 8);
		};
		var prior = await repository.GetPublicationAsync(key, ID) ?? throw new InvalidDataException();
		Ensure(repository.OnHeader == null && prior.Manifest.PublicationVersion == 2 && prior.Manifest.DependencyDigest == first.DependencyDigest);
		Count("manifest race", 1);
		await RejectAsync<OperationException>(async () => await prior.OpenAsync());
		Count("stale after race", 1, true);
		var current = await repository.GetPublicationAsync(key, ID) ?? throw new InvalidDataException();
		Ensure(current.Manifest.PublicationVersion == 3 && current.Manifest.DependencyDigest != first.DependencyDigest &&
			current.Manifest.Uses[3].Target.Revision == 8 && current.Manifest.Uses[0].Path[0] == Fixture.Segment);
		Count("new manifest", 1);
		await using var fresh = await current.OpenAsync();
		Count("new content", 1, true);

		using var source = new CancellationTokenSource();
		repository.OnHeader = () =>
		{
			repository.OnHeader = null;
			source.Cancel();
			return ValueTask.CompletedTask;
		};
		await RejectAsync<OperationCanceledException>(async () => await repository.GetPublicationAsync(key, ID, source.Token));
		Count("cancellation", 1);
		Ensure((await repository.GetPublicationAsync(key, ID))?.Manifest.PublicationVersion == 3);
		Count("after cancellation", 1);

		repository.OnHeader = async () =>
		{
			repository.OnHeader = null;
			await db.PublishAsync(4, 9);
		};
		await RejectAsync<InvalidDataException>(async () => await repository.ReadJoinedAsync(key, ID));
		Count("joined race, digest mismatch", 2);

		// 依赖行存在但无人使用。两次投影仍能算出原摘要，完整清单必须拒绝。
		await db.ExecuteAsync("""INSERT INTO "Reporting_ReportDependency" VALUES(@w,@id,1,'unused',0,@a)""", null, new byte[32]);
		Ensure((await repository.ReadJoinedAsync(key, ID))?.Manifest.PublicationVersion == 4);
		Count("joined omitted unused dependency", 2);
		await RejectAsync<InvalidDataException>(async () => await repository.GetPublicationAsync(key, ID));
		Count("manifest rejected unused dependency", 1);
		await db.ExecuteAsync("""DELETE FROM "Reporting_ReportDependency" WHERE "WorkspaceId"=@w AND "ReportId"=@id AND "DependencyId"='unused'""", null);

		trace.BeforeSecond = async () =>
		{
			trace.BeforeSecond = null;
			await db.PublishAsync(5, 10);
		};
		await RejectAsync<InvalidDataException>(async () => await repository.ReadAssociationsAsync(key, ID));
		Ensure(trace.BeforeSecond == null);
		Count("association race, digest mismatch", 3);

		var published = await db.PublishAsync(6, 11, async () =>
		{
			// 写事务已改头、已清空依赖，但尚未提交。读连接应取得完整的旧清单。
			var previous = await repository.GetPublicationAsync(key, ID) ?? throw new InvalidDataException();
			Ensure(previous.Manifest.PublicationVersion == 5 && previous.Manifest.Uses.Length == 4 &&
				previous.Manifest.Uses[3].Target.Revision == 10);
			Count("uncommitted replacement", 1);
		});
		var next = await repository.GetPublicationAsync(key, ID) ?? throw new InvalidDataException();
		Ensure(next.Manifest.PublicationVersion == 6 && next.Manifest.DependencyDigest == published.DependencyDigest);
		Count("after commit", 1);

		await db.ExecuteAsync("""UPDATE "Reporting_ReportPublication" SET "Content"=@a WHERE "WorkspaceId"=@w AND "ReportId"=@id""", null, new byte[6]);
		await RejectAsync<InvalidDataException>(async () => await next.OpenAsync());
		Count("corrupt body", 1, true);

		await db.ExecuteAsync("""UPDATE "Reporting_ReportDependencyUse" SET "Ordinal"=5 WHERE "WorkspaceId"=@w AND "ReportId"=@id AND "Ordinal"=3""", null);
		await RejectAsync<InvalidDataException>(async () => await repository.GetPublicationAsync(key, ID));
		Count("ordinal gap", 1);
		await db.ExecuteAsync("""UPDATE "Reporting_ReportDependencyUse" SET "Ordinal"=3,"PathDigest"=@a WHERE "WorkspaceId"=@w AND "ReportId"=@id AND "Ordinal"=5""", null, new byte[32]);
		await RejectAsync<InvalidDataException>(async () => await repository.GetPublicationAsync(key, ID));
		Count("corrupt path", 1);

		void Count(string scenario, int count, bool content = false)
		{
			Console.WriteLine($"  {scenario} = {trace.Statements.Count}");
			Ensure(trace.Statements.Count == count && trace.Statements.Any(sql => sql.Contains("Content", StringComparison.OrdinalIgnoreCase)) == content);
			trace.Statements.Clear();
		}
	}

	private static async Task RejectAsync<T>(Func<Task> callback) where T : Exception
	{
		try
		{
			await callback();
		}
		catch(T error) when(error is not OperationException operation || operation.Reason == "ReportPublicationChanged")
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

	#region 独立写入连接
	private sealed class Fixture(DbConnection connection, string dialect)
	{
		public readonly Guid Workspace = Guid.NewGuid();
		// UTF-8 非 ASCII 路径测试向量。
		public static readonly string Segment = System.Text.Encoding.UTF8.GetString([0xE6, 0x80, 0xBB, 0xE8, 0xAE, 0xA1]);
		public const string REPORT = "sales";
		public static readonly byte[] Content = "sample"u8.ToArray();

		public async Task<ReportManifest> PublishAsync(int version, int revision, Func<ValueTask>? onCleared = null)
		{
			var query = new ReportManifest.Key(ReportManifest.Kind.Query, "A42");
			var function = new ReportManifest.Key(ReportManifest.Kind.Function, "A42", revision);
			var hash = Checksum.Compute("SHA256", Content);
			var state = new ReportPublisher.State(this.Workspace, REPORT, 1, hash, version - 1);
			var manifest = ReportManifest.Create(state,
				[new(query, hash), new(function, hash)],
				[new([Fixture.Segment, "sales"], query), new(["lines"], query), new(["a/b", "c"], function), new(["a", "b/c"], function)]);
			await using var tx = await connection.BeginTransactionAsync();

			if(version == 1)
			{
				await this.ExecuteAsync("""INSERT INTO "Reporting_Report" VALUES(@w,@id,1,@a,'rptj',@b)""", tx, hash.Value.ToArray(), Content);
				await this.ExecuteAsync("""INSERT INTO "Reporting_ReportPublication" VALUES(@w,@id,1,@a,@b,'E1','rptj',@c)""",
					tx, hash.Value.ToArray(), manifest.DependencyDigest.Value.ToArray(), Content);
			}
			else
			{
				await this.ExecuteAsync("""
					UPDATE "Reporting_ReportPublication" SET "PublicationVersion"=@a,"DependencyDigest"=@b
					WHERE "WorkspaceId"=@w AND "ReportId"=@id AND "PublicationVersion"=@c
					""", tx, version, manifest.DependencyDigest.Value.ToArray(), version - 1);
				await this.ExecuteAsync("""DELETE FROM "Reporting_ReportDependencyUse" WHERE "WorkspaceId"=@w AND "ReportId"=@id""", tx);
				await this.ExecuteAsync("""DELETE FROM "Reporting_ReportDependency" WHERE "WorkspaceId"=@w AND "ReportId"=@id""", tx);
			}

			if(onCleared != null)
				await onCleared();

			foreach(var item in manifest.Dependencies)
				await this.ExecuteAsync("""INSERT INTO "Reporting_ReportDependency" VALUES(@w,@id,@a,@b,@c,@d)""", tx,
					(short)item.Identity.Kind, item.Identity.Id, item.Identity.Revision ?? 0, item.Digest.Value.ToArray());

			for(int i = manifest.Uses.Length - 1; i >= 0; i--)
			{
				var use = manifest.Uses[i];
				var path = ReportRepository.EncodePath(use.Path);
				await this.ExecuteAsync("""INSERT INTO "Reporting_ReportDependencyUse" VALUES(@w,@id,@a,@b,@c,@d,@e,@f)""", tx,
					i, (short)use.Target.Kind, use.Target.Id, use.Target.Revision ?? 0, path, SHA256.HashData(path));
			}

			await tx.CommitAsync();
			return manifest;
		}

		public async Task ExecuteAsync(string sql, DbTransaction? transaction, params object[] args)
		{
			await using var command = connection.CreateCommand();
			command.Transaction = transaction;
			command.CommandText = dialect == "mysql" ? sql.Replace('"', '`') : sql;
			Add("w", this.Workspace.ToString("N"));
			Add("id", REPORT);

			for(int i = 0; i < args.Length; i++)
				Add(((char)('a' + i)).ToString(), args[i]);

			if(await command.ExecuteNonQueryAsync() < 1)
				throw new InvalidOperationException();

			void Add(string name, object value)
			{
				var parameter = command.CreateParameter();
				parameter.ParameterName = name;
				parameter.Value = value;
				command.Parameters.Add(parameter);
			}
		}
	}
	#endregion
}
