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

using Zongsoft.Data.Metadata;
using Zongsoft.Data.Metadata.Profiles;

namespace Zongsoft.Reporting.Storages.Tests;

public class DataSourceSchemaTests
{
	#region 元数据
	[Theory]
	[InlineData("mysql", '`')]
	[InlineData("postgres", '"')]
	[InlineData("sqlite", '"')]
	public void TableAndColumnsMatchTheMapping(string dialect, char quote)
	{
		using var mapping = Open("Reporting.mapping");
		var entity = MetadataFile.Load(mapping).Entities["Reporting.DataSource"];
		Assert.Equal("Reporting_DataSource", entity.Alias);
		Assert.Equal(["WorkspaceId", "SourceId"], entity.Key.Select(key => key.Name));

		using var reader = new StreamReader(Open($"{dialect}.sql"));
		var sql = string.Join(' ', reader.ReadToEnd().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		Assert.Contains($"CREATE TABLE IF NOT EXISTS {quote}{entity.Alias}{quote}", sql);
		Assert.Contains($"PRIMARY KEY ({string.Join(", ", entity.Key.Select(key => $"{quote}{key.Name}{quote}"))})", sql);

		foreach(var (name, length) in new[] { ("WorkspaceId", 32), ("SourceId", 128), ("Driver", 64) })
		{
			var property = Assert.IsAssignableFrom<IDataEntitySimplexProperty>(entity.Properties[name]);
			Assert.Equal(name, property.Alias ?? property.Name);
			Assert.Equal(length, property.Length);
			Assert.False(property.Nullable);
			Assert.Contains($"{quote}{name}{quote} varchar({length}) NOT NULL", sql);
		}
	}
	#endregion

	#region SQLite
	[Fact]
	public void SqliteEnforcesWorkspaceKeyAndColumnLimits()
	{
		using var database = new SqliteConnection("Data Source=:memory:");
		database.Open();
		using var command = database.CreateCommand();
		using var reader = new StreamReader(Open("sqlite.sql"));
		command.CommandText = reader.ReadToEnd();
		command.ExecuteNonQuery();
		command.ExecuteNonQuery();

		var first = Guid.NewGuid().ToString("N");
		var second = Guid.NewGuid().ToString("N");
		Insert(first, "orders", "MySql");
		Insert(second, "orders", "MySql");
		Insert(first, "Orders", "PostgreSql");
		Insert(second, new string('x', 128), new string('d', 64));
		Reject(first, "orders", "SQLite");
		Reject(first + "0", "extra", "SQLite");
		Reject(first, new string('x', 129), "SQLite");
		Reject(first, "extra", new string('d', 65));
		Reject(first, "extra", null);

		command.Parameters.Clear();
		command.CommandText = """
			SELECT "SourceId", "Driver" FROM "Reporting_DataSource" WHERE "WorkspaceId" = $workspace ORDER BY "SourceId"
			""";
		command.Parameters.AddWithValue("$workspace", first);
		using var rows = command.ExecuteReader();
		Assert.True(rows.Read());
		Assert.Equal(("Orders", "PostgreSql"), (rows.GetString(0), rows.GetString(1)));
		Assert.True(rows.Read());
		Assert.Equal(("orders", "MySql"), (rows.GetString(0), rows.GetString(1)));
		Assert.False(rows.Read());

		void Insert(string workspace, string source, string? driver)
		{
			command.Parameters.Clear();
			command.CommandText = """
				INSERT INTO "Reporting_DataSource" ("WorkspaceId", "SourceId", "Driver") VALUES ($workspace, $source, $driver)
				""";
			command.Parameters.AddWithValue("$workspace", workspace);
			command.Parameters.AddWithValue("$source", source);
			command.Parameters.AddWithValue("$driver", (object?)driver ?? DBNull.Value);
			command.ExecuteNonQuery();
		}

		void Reject(string workspace, string source, string? driver)
		{
			var error = Assert.Throws<SqliteException>(() => Insert(workspace, source, driver));
			Assert.Equal(19, error.SqliteErrorCode);
		}
	}
	#endregion

	#region 辅助方法
	private static Stream Open(string name) => typeof(DataSourceSchemaTests).Assembly.GetManifestResourceStream(name)!;
	#endregion
}
