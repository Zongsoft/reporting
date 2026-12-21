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

using System.Data;
using System.Data.Common;

using Microsoft.Data.Sqlite;

using Zongsoft.Data.Metadata;
using Zongsoft.Data.Metadata.Profiles;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Tests.Data.Drivers;

public class DatabaseQueryDriverTests
{
	#region 查询执行
	[Fact]
	public async Task RunsApprovedMappingWithFrozenScopeClockAndScript()
	{
		var token = TestContext.Current.CancellationToken;
		var query = await Query.CreateAsync(token);
		await using var keeper = await query.InitializeAsync(token);
		var driver = query.CreateDriver();
		var catalog = new QueryCatalog([query.Entry]);
		var plan = ReportCompiler.Compile(query.Definition, new(queries: catalog.Resolve(query.Definition, token)), token).Plan;
		Assert.NotNull(plan);
		Assert.Equal("Reporting.Messages.ListByTopic", query.Mapping.Name);
		int checks = 0;
		var host = new QueryHost(catalog, [new(driver, "1.0")], (entry, args, _) =>
		{
			checks++;
			Assert.Same(query.Entry, entry);
			Assert.Equal("topic", Assert.Single(args).Parameter.Name);
			return ValueTask.FromResult(true);
		});

		// 报表执行不再访问可改写的元数据和分区字典。
		query.Command.Scriptor.SetScript("SQLite", "SELECT * FROM Messaging_Message");
		query.Values["Namespace"] = "B";
		query.Values["Timestamp"] = DateTime.MaxValue;

		await using(var results = await ReportExecutor.ExecuteAsync(plan, new(parameters: Inputs("orders")) { Host = host }, token))
		{
			var batch = await results.ReadAsync("items", token).SingleAsync(token);
			Assert.Equal(["id1", "id3"], batch.Rows.Select(row => row[0]));
			Assert.All(batch.Rows, row => Assert.Equal("orders", row[1]));
		}

		await using(var results = await ReportExecutor.ExecuteAsync(plan, new(parameters: Inputs("orders' OR 1=1 --")) { Host = host }, token))
			Assert.Empty((await results.ReadAsync("items", token).SingleAsync(token)).Rows);

		Assert.Equal(4, checks);
		Assert.Equal(2, query.Connections.Count);
		Assert.All(query.Connections, connection => Assert.Equal(ConnectionState.Closed, connection.State));
	}

	[Fact]
	public async Task RevokedApprovalPreventsOpeningTheConnection()
	{
		var token = TestContext.Current.CancellationToken;
		var query = await Query.CreateAsync(token);
		var catalog = new QueryCatalog([query.Entry]);
		var plan = ReportCompiler.Compile(query.Definition, new(queries: catalog.Resolve(query.Definition, token)), token).Plan;
		Assert.NotNull(plan);
		int checks = 0;
		var host = new QueryHost(catalog, [new(query.CreateDriver(), "1.0")], (_, _, _) => ValueTask.FromResult(++checks == 1));
		var input = new ReportExecutor.Input(parameters: Inputs("orders")) { Host = host };
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ReportExecutor.ExecuteAsync(plan, input, token).AsTask());
		Assert.Equal(2, checks);
		Assert.Empty(query.Connections);
	}
	#endregion

	#region 物理预检
	[Fact]
	public async Task RejectsEmptyScopeUnknownHostValuesAndUnsafePhysicalTypes()
	{
		var query = await Query.CreateAsync(TestContext.Current.CancellationToken);
		query.Values.Remove("Namespace");
		Assert.Throws<UnauthorizedAccessException>(() => query.CreateDriver());
		query.Values["Namespace"] = "  ";
		Assert.Throws<UnauthorizedAccessException>(() => query.CreateDriver());
		query.Values["Namespace"] = new string('n', 129);
		Assert.Throws<UnauthorizedAccessException>(() => query.CreateDriver());
		query.Values["Namespace"] = "A";
		query.Values["Topic"] = "override";
		Assert.Throws<ArgumentException>(() => query.CreateDriver());
		query.Values.Remove("Topic");
		query.Values["Timestamp"] = DateTime.SpecifyKind((DateTime)query.Values["Timestamp"], DateTimeKind.Local);
		Assert.Throws<UnauthorizedAccessException>(() => query.CreateDriver());
		Assert.Empty(query.Connections);
	}

	[Fact]
	public async Task RejectsDriftInScriptColumnsAndParameterContracts()
	{
		var query = await Query.CreateAsync(TestContext.Current.CancellationToken);
		var command = query.Command;
		var parameters = new Dictionary<string, string?> { ["Namespace"] = null, ["Topic"] = "namespace", ["Timestamp"] = null };
		Assert.Throws<ArgumentException>(() => new DatabaseQueryDriver.Mapping(command, "SQLite", parameters, ["Identifier", "Topic"]));
		parameters["Topic"] = "topic";
		parameters["topic"] = "other";
		Assert.Throws<ArgumentException>(() => new DatabaseQueryDriver.Mapping(command, "SQLite", parameters, ["Identifier", "Topic"]));
		parameters.Remove("topic");
		parameters.Remove("Timestamp");
		Assert.Throws<ArgumentException>(() => new DatabaseQueryDriver.Mapping(command, "SQLite", parameters, ["Identifier", "Topic"]));
		Assert.Throws<ArgumentException>(() => query.CreateDriver(mapping: Map(command, ["Topic", "Identifier"])));
		Assert.Throws<ArgumentException>(() => Map(command, ["Identifier", "identifier"]));
		Assert.Throws<ArgumentException>(() => Map(command, dialect: "MySQL"));
		Assert.Throws<ArgumentException>(() => query.CreateDriver(entry: query.Approve(length: 513)));
		Assert.Throws<ArgumentException>(() => query.CreateDriver(entry: query.Approve(length: null)));
		Assert.Throws<ArgumentException>(() => query.CreateDriver(entry: query.Approve(index: 1)));
		command.Scriptor.SetScript("SQLite", "SELECT Identifier, Topic FROM Messaging_Message");
		Assert.Throws<ArgumentException>(() => query.CreateDriver(mapping: Map(command)));
		command.Mutability = DataCommandMutability.Update;
		Assert.Throws<ArgumentException>(() => Map(command));
		command.Mutability = DataCommandMutability.None;
		var topic = Assert.IsType<DataCommandParameter>(command.Parameters["Topic"]);
		topic.Direction = ParameterDirection.Output;
		Assert.Throws<ArgumentException>(() => Map(command));
		topic.Direction = ParameterDirection.Input;
		topic.Type = Zongsoft.Data.DataType.Json;
		Assert.Throws<ArgumentException>(() => Map(command));
		Assert.Empty(query.Connections);
	}
	#endregion

	#region 释放与隔离
	[Fact]
	public async Task RejectsActiveConnectionsWithoutClosingTheirOwners()
	{
		var token = TestContext.Current.CancellationToken;
		var query = await Query.CreateAsync(token);
		await using var keeper = await query.InitializeAsync(token);
		var driver = new DatabaseQueryDriver([new(query.Entry, query.Mapping, () => keeper, (_, _) => true, query.Values)]);
		await using var reader = await driver.OpenAsync(query.Context(), new(10, 10, 1, 4096), token);
		await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());
		Assert.False(reader.TryGetCompletion(out _));
		Assert.Equal(ConnectionState.Open, keeper.State);
	}

	[Fact]
	public async Task ReleasesTheConnectionWhenExecutionFailsOrRowsExceedTheLimit()
	{
		var token = TestContext.Current.CancellationToken;
		var query = await Query.CreateAsync(token);
		var driver = query.CreateDriver();

		// 先在尚未创建表的数据库中执行，确认真实提供程序抛错后连接已归还。
		await using var failed = await driver.OpenAsync(query.Context(), new(10, 10, 1, 4096), token);
		await Assert.ThrowsAsync<SqliteException>(() => failed.ReadAsync(token).ToListAsync(token).AsTask());
		Assert.False(failed.TryGetCompletion(out _));
		Assert.Equal(ConnectionState.Closed, Assert.Single(query.Connections).State);

		await using var keeper = await query.InitializeAsync(token);
		await using var limited = await driver.OpenAsync(query.Context(), new(1, 10, 1, 4096), token);
		await Assert.ThrowsAsync<InvalidDataException>(() => limited.ReadAsync(token).ToListAsync(token).AsTask());
		Assert.False(limited.TryGetCompletion(out _));
		Assert.Equal(ConnectionState.Closed, query.Connections[1].State);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ChecksActualConnectionBeforeAndAfterOpening(bool after)
	{
		var token = TestContext.Current.CancellationToken;
		var query = await Query.CreateAsync(token);
		int checks = 0;
		var driver = query.CreateDriver(verify: (_, connection) =>
		{
			checks++;
			return after && connection.State == ConnectionState.Closed;
		});

		await using var reader = await driver.OpenAsync(query.Context(), new(10, 10, 1, 4096), token);
		await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());
		Assert.Equal(after ? 2 : 1, checks);
		Assert.False(reader.TryGetCompletion(out _));
		Assert.Equal(ConnectionState.Closed, Assert.Single(query.Connections).State);
	}

	[Fact]
	public async Task IndependentReadersReleaseOnlyTheirOwnConnectionWhenCanceled()
	{
		var token = TestContext.Current.CancellationToken;
		using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
		var query = await Query.CreateAsync(token);
		await using var keeper = await query.InitializeAsync(token);
		var driver = query.CreateDriver();
		var context = query.Context();
		var limits = new DatasetReader.Limits(10, 10, 1, 4096);
		await using var first = await driver.OpenAsync(context, limits, cancellation.Token);
		await using var second = await driver.OpenAsync(context, limits, token);
		await using var left = first.ReadAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);
		await using var right = second.ReadAsync(token).GetAsyncEnumerator(token);
		Assert.Empty(query.Connections);
		Assert.True(await left.MoveNextAsync());
		Assert.True(await right.MoveNextAsync());
		Assert.Equal(2, query.Connections.Count);
		Assert.NotSame(query.Connections[0], query.Connections[1]);
		Assert.All(query.Connections, connection => Assert.Equal(ConnectionState.Open, connection.State));
		await cancellation.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left.MoveNextAsync().AsTask());
		Assert.False(first.TryGetCompletion(out _));
		Assert.Equal(ConnectionState.Closed, query.Connections[0].State);
		Assert.Equal(ConnectionState.Open, query.Connections[1].State);
		Assert.True(await right.MoveNextAsync());
		Assert.Equal("id3", Assert.Single(right.Current.Rows)[0]);
		Assert.False(await right.MoveNextAsync());
		Assert.True(second.TryGetCompletion(out _));
		Assert.Equal(ConnectionState.Closed, query.Connections[1].State);
	}

	[Theory]
	[InlineData("SELECT Topic, Identifier FROM Messaging_Message WHERE 0")]
	[InlineData("SELECT Identifier, Expiration AS Topic FROM Messaging_Message WHERE 0")]
	[InlineData("SELECT Identifier, Topic FROM Messaging_Message WHERE 0; SELECT 1")]
	public async Task RejectsSchemaDriftAndAdditionalResultsEvenWithoutRows(string script)
	{
		var token = TestContext.Current.CancellationToken;
		var query = await Query.CreateAsync(token, script);
		await using var keeper = await query.InitializeAsync(token);
		var driver = query.CreateDriver();
		await using var reader = await driver.OpenAsync(query.Context(), new(10, 10, 1, 4096), token);
		await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());
		Assert.False(reader.TryGetCompletion(out _));
		Assert.Equal(ConnectionState.Closed, Assert.Single(query.Connections).State);
	}
	#endregion

	#region 辅助方法
	private static Dictionary<string, object?> Inputs(string topic) => new() { ["filter"] = topic };

	private static DatabaseQueryDriver.Mapping Map(IDataCommand command, string[]? columns = null, string dialect = "SQLite") =>
		new(command, dialect, new Dictionary<string, string?>
		{
			["Namespace"] = null,
			["Topic"] = "topic",
			["Timestamp"] = null,
		}, columns ?? ["Identifier", "Topic"]);
	#endregion

	#region 嵌套类型
	private sealed class Query
	{
		private readonly string _settings = $"Data Source=messages{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";

		private Query(ReportDefinition definition, IDataCommand command)
		{
			this.Definition = definition;
			this.Command = command;
			this.Mapping = Map(command);
			this.Entry = this.Approve();
		}

		public ReportDefinition Definition { get; }
		public IDataCommand Command { get; }
		public DatabaseQueryDriver.Mapping Mapping { get; }
		public QueryCatalog.Entry Entry { get; }
		public List<SqliteConnection> Connections { get; } = [];
		public Dictionary<string, object> Values { get; } = new()
		{
			["Namespace"] = "A",
			["Timestamp"] = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc),
		};

		public static async Task<Query> CreateAsync(CancellationToken cancellation, string? script = null)
		{
			var assembly = typeof(DatabaseQueryDriverTests).Assembly;
			using var mapping = assembly.GetManifestResourceStream("Reporting.Messages.mapping")!;
			var command = MetadataFile.Load(mapping).Commands["Reporting.Messages.ListByTopic"];

			if(script != null)
				command.Scriptor.SetScript("SQLite", script);

			using var stream = assembly.GetManifestResourceStream("messages.rptj")!;
			var report = await ReportDefinitionReader.ReadAsync(stream, cancellation);
			Assert.NotNull(report.Definition);
			return new(report.Definition, command);
		}

		public QueryCatalog.Entry Approve(int? length = 512, int index = 0)
		{
			var source = new QueryCatalog.Source(new("catalog/messages", 7), "messages", "Database", "1.0");
			var descriptor = new QueryDescriptor([new("topic", FieldType.String, false, length: length)], this.Definition.Datasets["items"].Schema);
			return QueryCatalog.Entry.ForQuery(source, "Q1", new QueryRequest.Command(this.Mapping.Name, index), descriptor, this.Mapping.Digest);
		}

		public DatabaseQueryDriver CreateDriver(DatabaseQueryDriver.Mapping? mapping = null, QueryCatalog.Entry? entry = null,
			Func<QueryCatalog.Source, DbConnection, bool>? verify = null) =>
			new([new(entry ?? this.Entry, mapping ?? this.Mapping, this.CreateConnection, verify ?? this.Verify, this.Values)]);

		public QueryContext Context()
		{
			var values = ParameterValues.Bind(this.Definition.Parameters, Inputs("orders"));
			var arguments = QueryBinder.Bind(this.Definition, "items", this.Entry.Descriptor, values);
			return new(this.Definition.Datasets["items"], this.Entry, arguments, arguments);
		}

		public async Task<SqliteConnection> InitializeAsync(CancellationToken cancellation)
		{
			var connection = new SqliteConnection(_settings);

			try
			{
				await connection.OpenAsync(cancellation);
				await using var command = connection.CreateCommand();
				command.CommandText = """
					CREATE TABLE Messaging_Message(Identifier TEXT NOT NULL, Topic TEXT NOT NULL, Namespace TEXT NOT NULL, Expiration TEXT NULL);
					INSERT INTO Messaging_Message VALUES
						('id3','orders','A','2026-12-17 01:00:00'),
						('id4','orders','B',NULL),
						('id1','orders','A',NULL),
						('id2','other','A',NULL),
						('id5','orders','A','2026-12-17 00:00:00'),
						('id6','orders','A','2026-12-16 23:00:00');
					""";
				await command.ExecuteNonQueryAsync(cancellation);
				return connection;
			}
			catch
			{
				await connection.DisposeAsync();
				throw;
			}
		}

		private DbConnection CreateConnection()
		{
			var connection = new SqliteConnection(_settings);
			this.Connections.Add(connection);
			return connection;
		}

		private bool Verify(QueryCatalog.Source source, DbConnection connection) =>
			source.SourceId == "messages" && connection is SqliteConnection && connection.ConnectionString == _settings;
	}
	#endregion
}
