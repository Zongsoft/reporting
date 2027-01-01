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

using Zongsoft.Common;
using Zongsoft.Data;
using Zongsoft.Data.SQLite;
using Zongsoft.Data.Metadata.Profiles;
using Zongsoft.Data.SQLite.Configuration;

using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Storages.Catalogs;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Storages.Tests.Catalogs;

// 与事务测试串行登记进程内驱动和映射。每个用例使用独立的真实文件。
[Collection(nameof(SqliteTransactionTests))]
public sealed partial class ReportRepositoryTests : IAsyncLifetime
{
	#region 常量定义
	private const string REPORT = "daily";
	private const string ACTOR = "Alice";
	#endregion

	#region 私有变量
	private readonly Guid _workspace = Guid.NewGuid();
	private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("reporting-catalog-");
	private readonly List<string> _entities = [];
	private readonly List<string> _commands = [];
	private bool _driver;
	#endregion

	#region 准备与清理
	private string FilePath => Path.Combine(_directory.FullName, "catalog.db");

	public async ValueTask InitializeAsync()
	{
		var token = TestContext.Current.CancellationToken;
		await using var connection = this.Connect();
		await connection.OpenAsync(token);
		await using var command = connection.CreateCommand();
		command.CommandText = "PRAGMA journal_mode=WAL";
		Assert.Equal("wal", await command.ExecuteScalarAsync(token));

		using var reader = new StreamReader(Open("Publication.sql"));
		command.CommandText = await reader.ReadToEndAsync(token);
		await command.ExecuteNonQueryAsync(token);
		await command.ExecuteNonQueryAsync(token);

		if(!DataEnvironment.Drivers.Contains(SQLiteDriver.NAME))
		{
			DataEnvironment.Drivers.Add(SQLiteDriver.Instance);
			_driver = true;
		}

		foreach(string name in new[] { "Catalog.Reading.mapping", "Catalog.Writing.mapping" })
		{
			using var stream = Open(name);
			var mapping = MetadataFile.Load(stream);

			foreach(var entity in mapping.Entities)
			{
				if(Mapping.Default.Entities.TryAdd(entity))
					_entities.Add(entity.QualifiedName);
			}

			foreach(var item in mapping.Commands)
			{
				if(Mapping.Default.Commands.TryAdd(item))
					_commands.Add(item.QualifiedName);
			}
		}
	}

	public ValueTask DisposeAsync()
	{
		foreach(var name in _commands)
			Mapping.Default.Commands.Remove(name);

		foreach(var name in _entities)
			Mapping.Default.Entities.Remove(name);

		if(_driver)
			DataEnvironment.Drivers.Remove(SQLiteDriver.Instance);

		_directory.Delete(true);
		return default;
	}
	#endregion

	#region 草稿竞争
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public async Task OnlyOneWriterCanSaveTheSameDraftVersion(long expected)
	{
		var token = TestContext.Current.CancellationToken;
		await using var left = this.CreateAccess();
		await using var right = this.CreateAccess();
		var first = new ReportRepository(left, ACTOR);
		var second = new ReportRepository(right, "Bob");

		if(expected == 1)
			await first.SaveAsync(_workspace, REPORT, 0, new Source("snapshotView.rptj"), token);

		var old = await first.GetDraftAsync(_workspace, REPORT, token);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int opened = 0;
		var writers = await Task.WhenAll(SaveAsync(first, "regionalDaily.rptj"), SaveAsync(second, "regionalDaily.rptx"));
		var winner = Assert.Single(writers, item => item != null);
		Assert.NotNull(winner);
		Assert.Equal(2, opened);
		Assert.Equal(expected + 1, winner.DraftVersion);
		Assert.Equal(0, winner.PublicationVersion);

		await using var fresh = this.CreateAccess();
		var repository = new ReportRepository(fresh, ACTOR);
		var current = await repository.GetDraftAsync(_workspace, REPORT, token);
		Assert.NotNull(current);
		Assert.Equal(winner, current.State);
		Assert.Null(await repository.GetPublicationAsync(_workspace, REPORT, token));
		Assert.Null(await repository.GetDraftAsync(Guid.NewGuid(), REPORT, token));
		Assert.Null(await repository.GetDraftAsync(_workspace, "Daily", token));
		string file = writers[0] != null ? "regionalDaily.rptj" : "regionalDaily.rptx";
		Assert.Equal(await ReadAsync(new Source(file), token), await ReadAsync(current, token));

		if(old != null)
			await ConflictAsync("ReportDraftChanged", () => old.OpenAsync(token).AsTask());

		async Task<State?> SaveAsync(ReportRepository target, string fileName)
		{
			var source = new Source(fileName, cancellation =>
			{
				// 两次保存都已进入取稿，且业务输入不应被数据库写锁包围。
				Assert.Null(Transaction.Current);
				if(Interlocked.Increment(ref opened) == 2)
					gate.SetResult();

				return gate.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
			});

			try
			{
				return await target.SaveAsync(_workspace, REPORT, expected, source, token);
			}
			catch(OperationException error) when(error.Reason == "ReportDraftChanged")
			{
				return null;
			}
		}
	}
	#endregion

	#region 辅助方法
	private static Stream Open(string name) => typeof(ReportRepositoryTests).Assembly.GetManifestResourceStream(name)!;

	private SqliteConnection Connect() => new(new SqliteConnectionStringBuilder
	{
		DataSource = this.FilePath,
		Pooling = false,
		ForeignKeys = true,
		DefaultTimeout = 5,
	}.ToString());

	private DataAccessor CreateAccess()
	{
		const string NAME = "Reporting";
		var settings = SQLiteConnectionSettingsDriver.Instance.GetSettings(NAME, $"DataSource={this.FilePath};Mode=ReadWrite;Pooling=false;ForeignKeys=true");
		return DataAccessorProvider.Instance.Create(NAME, new DataAccessOptions([settings]));
	}

	private static ReportPublisher Publisher(IReportRepository repository) =>
		new(repository, new ReportCompiler.Dependencies(functions: [ReportCompiler.Dependencies.Function.Compare]));

	private static async Task<byte[]> ReadAsync(IReportDescriptor descriptor, CancellationToken cancellation)
	{
		await using var stream = await descriptor.OpenAsync(cancellation);
		Assert.False(stream.CanWrite);
		using var buffer = new MemoryStream();
		await stream.CopyToAsync(buffer, cancellation);
		return buffer.ToArray();
	}

	private static async Task ConflictAsync(string reason, Func<Task> action) =>
		Assert.Equal(reason, (await Assert.ThrowsAsync<OperationException>(action)).Reason);

	private async Task ExecuteAsync(string sql, CancellationToken cancellation)
	{
		await using var connection = this.Connect();
		await connection.OpenAsync(cancellation);
		await using var command = connection.CreateCommand();
		command.CommandText = sql;
		await command.ExecuteNonQueryAsync(cancellation);
	}

	private sealed class Source(string file, Func<CancellationToken, Task>? wait = null) :
		ReportDescriptorBase(file, file, Path.GetExtension(file)[1..])
	{
		public override async ValueTask<Stream> OpenAsync(CancellationToken cancellation = default)
		{
			cancellation.ThrowIfCancellationRequested();
			if(wait != null)
				await wait(cancellation);

			return Open(this.Name);
		}
	}
	#endregion
}
