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

using Microsoft.Data.Sqlite;

using Zongsoft.Data;
using Zongsoft.Data.SQLite;
using Zongsoft.Data.Transactions;
using Zongsoft.Data.Metadata.Profiles;
using Zongsoft.Data.SQLite.Configuration;

namespace Zongsoft.Reporting.Storages.Tests.Catalogs;

// 驱动与命令映射登记在进程内的集合中，测试退出前撤回本次添加的条目。
[CollectionDefinition(nameof(SqliteTransactionTests), DisableParallelization = true)]
public sealed class SqliteTransactionCollection { }

[Collection(nameof(SqliteTransactionTests))]
public sealed class SqliteTransactionTests : IAsyncLifetime
{
	#region 常量定义
	private const string READ = "Reporting.Tests.Transactions.GetDriver";
	private const string CHANGE = "Reporting.Tests.Transactions.ChangeDriver";
	#endregion

	#region 私有变量
	private readonly Guid _workspace = Guid.NewGuid();
	private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("reporting-transactions-");
	private readonly List<string> _commands = [];
	private bool _driver;
	private bool _entity;
	#endregion

	#region 准备与清理
	private string FilePath => Path.Combine(_directory.FullName, "catalog.db");

	public async ValueTask InitializeAsync()
	{
		var token = TestContext.Current.CancellationToken;
		await using var connection = Connect(this.FilePath);
		await connection.OpenAsync(token);
		await using var command = connection.CreateCommand();
		command.CommandText = "PRAGMA journal_mode=WAL";
		Assert.Equal("wal", await command.ExecuteScalarAsync(token));

		using var reader = new StreamReader(Open("sqlite.sql"));
		command.CommandText = await reader.ReadToEndAsync(token);
		await command.ExecuteNonQueryAsync(token);
		await command.ExecuteNonQueryAsync(token);

		if(!DataEnvironment.Drivers.Contains(SQLiteDriver.NAME))
		{
			DataEnvironment.Drivers.Add(SQLiteDriver.Instance);
			_driver = true;
		}

		using var schema = Open("Reporting.mapping");
		_entity = Mapping.Entities.TryAdd(MetadataFile.Load(schema).Entities["Reporting.DataSource"]);

		using var mapping = Open("Transactions.mapping");
		foreach(var item in MetadataFile.Load(mapping).Commands)
		{
			Mapping.Commands.Add(item);
			_commands.Add(item.QualifiedName);
		}
	}

	public ValueTask DisposeAsync()
	{
		foreach(var name in _commands)
			Mapping.Commands.Remove(name);

		if(_entity)
			Mapping.Entities.Remove("Reporting.DataSource");
		if(_driver)
			DataEnvironment.Drivers.Remove(SQLiteDriver.Instance);

		_directory.Delete(true);
		return default;
	}
	#endregion

	#region 事务边界
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task RepositoryAndNamedCommandsShareOnePhysicalTransaction(bool commit)
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = CreateAccess(this.FilePath);
		var repository = new DataSourceRepository(access);
		Assert.Null(Transaction.Current);

		await using(var transaction = new Transaction())
		{
			await repository.AddAsync(_workspace, new() { SourceId = "orders", Driver = "MySql" }, token);
			Assert.Equal(1, await this.ChangeAsync(access, "MySql", "SQLite", token));
			Assert.Equal("SQLite", await this.ReadAsync(access, token));
			Assert.Null(await this.InspectAsync(this.FilePath, token));

			var expected = commit ? TransactionStatus.Committed : TransactionStatus.Aborted;
			var completion = commit ? await transaction.CommitAsync(token) : await transaction.RollbackAsync(token);
			Assert.Equal(expected, completion.Status);
			Assert.Equal(expected, Assert.Single(completion.Enlistments).Status);
			Assert.False(completion.HasFailures);
		}

		Assert.Null(Transaction.Current);
		Assert.Equal(commit ? "SQLite" : null, await this.InspectAsync(this.FilePath, token));
	}

	[Theory]
	[InlineData("missing")]
	[InlineData("unknown")]
	[InlineData("duplicate")]
	[InlineData("length")]
	public async Task StrictBindingFailureRollsBackTheEarlierInsert(string reason)
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = CreateAccess(this.FilePath);
		Parameter[] key = [new("WorkspaceId", _workspace.ToString("N")), new("SourceId", "orders"), new("Expected", "MySql")];
		Parameter[] parameters = reason switch
		{
			"missing" => key,
			"unknown" => [.. key, new("Driver", "SQLite"), new("Other", 1)],
			"duplicate" => [.. key, new("Driver", "SQLite"), new("driver", "PostgreSql")],
			_ => [.. key, new("Driver", new string('X', 65))],
		};

		await using(var transaction = new Transaction())
		{
			await new DataSourceRepository(access).AddAsync(_workspace, new() { SourceId = "orders", Driver = "MySql" }, token);
			await Assert.ThrowsAnyAsync<ArgumentException>(() =>
				access.ExecuteAsync(CHANGE, parameters, new DataExecuteOptions { Strict = true }, token).AsTask());
			Assert.Equal(TransactionStatus.Aborted, (await transaction.RollbackAsync(token)).Status);
		}

		Assert.Null(await this.InspectAsync(this.FilePath, token));
	}

	[Fact]
	public async Task IndependentWriterMustRetryAndRecheckItsConditionAfterTheLockIsReleased()
	{
		var token = TestContext.Current.CancellationToken;
		await using var access = CreateAccess(this.FilePath);
		await new DataSourceRepository(access).AddAsync(_workspace, new() { SourceId = "orders", Driver = "MySql" }, token);

		await using var contender = Connect(this.FilePath);
		await contender.OpenAsync(token);
		await using var command = contender.CreateCommand();
		command.CommandTimeout = 1;
		command.CommandText = """
			UPDATE "Reporting_DataSource" SET "Driver" = 'PostgreSql'
			WHERE "WorkspaceId" = $workspace AND "SourceId" = 'orders' AND "Driver" = 'MySql'
			""";
		command.Parameters.AddWithValue("$workspace", _workspace.ToString("N"));

		await using(var transaction = new Transaction())
		{
			Assert.Equal(1, await this.ChangeAsync(access, "MySql", "SQLite", token));
			Assert.Equal("MySql", await this.InspectAsync(this.FilePath, token));
			var error = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync(token));
			Assert.Equal(5, error.SqliteErrorCode); // SQLITE_BUSY
			Assert.Equal(TransactionStatus.Committed, (await transaction.CommitAsync(token)).Status);
		}

		Assert.Equal(0, await command.ExecuteNonQueryAsync(token));
		Assert.Equal("SQLite", await this.InspectAsync(this.FilePath, token));
	}
	#endregion

	#region 备份与恢复
	[Fact]
	public async Task OnlineBackupRestoresOnlyTheCommittedCatalog()
	{
		var token = TestContext.Current.CancellationToken;
		var backup = Path.Combine(_directory.FullName, "backup.db");
		var restored = Path.Combine(_directory.FullName, "restored.db");
		await using var access = CreateAccess(this.FilePath);
		await new DataSourceRepository(access).AddAsync(_workspace, new() { SourceId = "orders", Driver = "MySql" }, token);

		await using(var transaction = new Transaction())
		{
			Assert.Equal(1, await this.ChangeAsync(access, "MySql", "SQLite", token));
			await CopyAsync(this.FilePath, backup, token);
			Assert.Equal(TransactionStatus.Committed, (await transaction.CommitAsync(token)).Status);
		}

		await CopyAsync(backup, restored, token);
		Assert.Equal("SQLite", await this.InspectAsync(this.FilePath, token));
		Assert.Equal("MySql", await this.InspectAsync(restored, token));
		await using var recovered = CreateAccess(restored);
		Assert.Equal("MySql", await this.ReadAsync(recovered, token));
	}
	#endregion

	#region 辅助方法
	private static Stream Open(string name) => typeof(SqliteTransactionTests).Assembly.GetManifestResourceStream(name)!;

	private static SqliteConnection Connect(string file) => new(new SqliteConnectionStringBuilder
	{
		DataSource = file,
		Pooling = false,
		ForeignKeys = true,
		DefaultTimeout = 2,
	}.ToString());

	private static DataAccess CreateAccess(string file)
	{
		const string NAME = "ReportingTransactions";
		var settings = SQLiteConnectionSettingsDriver.Instance.GetSettings(NAME, $"DataSource={file};Pooling=false;Mode=ReadWrite");
		return DataAccessProvider.Instance.Create(NAME, new DataAccessOptions([settings]));
	}

	private ValueTask<int> ChangeAsync(IDataAccess access, string expected, string driver, CancellationToken cancellation) =>
		access.ExecuteAsync(CHANGE, [new("WorkspaceId", _workspace.ToString("N")), new("SourceId", "orders"),
			new("Expected", expected), new("Driver", driver)], new DataExecuteOptions { Strict = true }, cancellation);

	private ValueTask<object> ReadAsync(IDataAccess access, CancellationToken cancellation) =>
		access.ExecuteScalarAsync(READ, [new("WorkspaceId", _workspace.ToString("N")), new("SourceId", "orders")],
			new DataExecuteOptions { Strict = true }, cancellation);

	private async Task<object?> InspectAsync(string file, CancellationToken cancellation)
	{
		await using var connection = Connect(file);
		await connection.OpenAsync(cancellation);
		await using var command = connection.CreateCommand();
		command.CommandText = """
			SELECT "Driver" FROM "Reporting_DataSource" WHERE "WorkspaceId" = $workspace AND "SourceId" = 'orders'
			""";
		command.Parameters.AddWithValue("$workspace", _workspace.ToString("N"));
		return await command.ExecuteScalarAsync(cancellation);
	}

	private static async Task CopyAsync(string source, string target, CancellationToken cancellation)
	{
		await using var original = Connect(source);
		await using var copy = Connect(target);
		await original.OpenAsync(cancellation);
		await copy.OpenAsync(cancellation);
		original.BackupDatabase(copy);
		await using var command = copy.CreateCommand();
		command.CommandText = "PRAGMA integrity_check";
		Assert.Equal("ok", await command.ExecuteScalarAsync(cancellation));
	}
	#endregion
}
