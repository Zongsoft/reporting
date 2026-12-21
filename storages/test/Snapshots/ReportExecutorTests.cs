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

using System.Collections.Immutable;

using Zongsoft.IO.Compression;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Rendering;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Runtime.Snapshots;
using Zongsoft.Reporting.Storages.Snapshots;

namespace Zongsoft.Reporting.Storages.Tests.Snapshots;

public class ReportExecutorTests : IDisposable
{
	#region 私有变量
	private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("reporting-execution-");
	private readonly ISnapshotStore.Key _key = new(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid());
	private static readonly ResultSchema _schema = new([new("amount", "Amount", FieldType.Int64, false, FieldRole.Measure), new("region", "Region", FieldType.String, false, FieldRole.Dimension)]);
	#endregion

	#region 报表执行
	[Theory]
	[InlineData("snapshotView.rptj")]
	[InlineData("snapshotView.rptx")]
	public async Task ExecutesDefinitionFileAndRendersTheStoredRows(string name)
	{
		var token = TestContext.Current.CancellationToken;
		await using var file = typeof(ReportExecutorTests).Assembly.GetManifestResourceStream(name)!;
		var definition = await ReportDefinitionReader.ReadAsync(file, name.EndsWith(".rptj", StringComparison.Ordinal) ?
			ReportDefinitionFormat.Json : ReportDefinitionFormat.Xml, token);
		Assert.True(definition.Succeeded);
		var report = definition.Definition!;
		var batch = new RecordBatch(report.Datasets["suppliedRows"].Schema, [["East", 12.50m], ["West", 20m]]);
		var input = new ReportExecutor.Input([ReportExecutor.Input.Slot.From("inputRows", batch)]);
		var store = new FileSnapshotStore(_home.FullName);
		var plan = ReportCompiler.Compile(report, cancellation: token).Plan!;
		await using var result = await ReportExecutor.ExecuteAsync(plan, input, store, _key, "sales", 1, token);
		Assert.Equal(2, (await result.ReadAsync("suppliedRows", token).SingleAsync(token)).Rows.Length);
		var request = new RenderRequest(_key.WorkspaceId, _key.RunId, Guid.NewGuid(), _key.SnapshotId, "sales", 1, "csv", 1);
		var lease = new OutputLease(Guid.NewGuid(), request, DateTimeOffset.MaxValue);
		var source = new RenderInput(result.Snapshot!, lease.Id, _ => ValueTask.FromResult<OutputLease?>(lease), result.ReadAsync);
		var output = new ReportOutput.Records("csv", async (data, stream, cancellation) =>
		{
			await foreach(var part in data.ReadResultAsync("suppliedRows", cancellation).WithCancellation(cancellation))
			{
				foreach(var row in part.Rows)
				{
					var text = FormattableString.Invariant($"{row[0]},{row[1]:F2}\n");
					await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text), cancellation);
				}
			}
		});

		using var destination = new MemoryStream();
		await ReportRenderer.RenderAsync(request, source, output, destination, cancellation: token);
		Assert.Equal("East,12.50\nWest,20.00\n", System.Text.Encoding.UTF8.GetString(destination.ToArray()));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ExecutesEachPhysicalSourceOnceAndCalculatesFromSealedResults(bool persist)
	{
		var token = TestContext.Current.CancellationToken;
		var definition = CreateReport();
		var store = new FileSnapshotStore(_home.FullName);
		int opened = 0, calculations = 0;
		var input = new ReportExecutor.Input([
			new("orders", _schema, _ =>
			{
				opened++;
				var source = new[] { Repeat(31), Repeat(0), Repeat(4066) };
				return ValueTask.FromResult(DatasetReader.Create(_schema, source.ToAsyncEnumerable(), new(4097)));
			}),
			ReportExecutor.Input.Slot.From("none", Repeat(0)),
		])
		{
			Compression = Compressor.Options.Parse("br:4096"),
			Limits = new() { BatchRows = 64, MaxTotalRows = 4098 },
			Calculate = async (calculation, inputs, cancellation) =>
			{
				calculations++;
				Assert.Equal("total", calculation.Name);
				Assert.Equal("values", inputs[0].Alias);
				Assert.Equal("empty", inputs[1].Alias);
				Assert.Empty((await inputs[1].Batches.SingleAsync(cancellation)).Rows);
				long total = 0;

				await foreach(var batch in inputs[0].Batches.WithCancellation(cancellation))
				{
					foreach(var row in batch.Rows)
						total += (long)row[0]!;
				}

				return DatasetReader.Create(_schema, new[] { new RecordBatch(_schema, [[total, "A"]]) }.ToAsyncEnumerable(), new(1));
			},
		};

		await using var result = persist ?
			await ReportExecutor.ExecuteAsync(definition, input, store, _key, "stores", 3, token) :
			await ReportExecutor.ExecuteAsync(definition, input, token);

		Assert.Equal(new[] { "sales", "review", "empty", "total" }, result.Results.Select(item => item.Name));
		Assert.Equal(new long[] { 4097, 4097, 0, 1 }, result.Results.Select(item => item.RowCount));
		Assert.Equal(4097L, (await result.ReadAsync("total", token).SingleAsync(token)).Rows[0][0]);
		Assert.Equal(4097L, await CountAsync("sales"));
		Assert.Equal(4097L, await CountAsync("review"));
		Assert.Equal(4097L, await CountAsync("sales"));
		Assert.Equal(0L, await CountAsync("empty"));
		Assert.Equal(1, opened);
		Assert.Equal(1, calculations);

		if(persist)
		{
			Assert.NotNull(result.Snapshot);
			Assert.Equal(_key.RunId, result.Snapshot.RunId);
			Assert.Equal(_key.SnapshotId, result.Snapshot.SnapshotId);
			var files = Directory.GetFiles(Path.Combine(_home.FullName, _key.ToString()), "*.bin");
			Assert.Equal(3, files.Length);
			var reopened = new FileSnapshotStore(_home.FullName);
			Assert.Equal(_key, Assert.Single(await reopened.ScanAsync(_key.WorkspaceId, token).ToListAsync(token)));
			await using var file = await reopened.OpenAsync(_key, 2, token);
			var magic = new byte[4];
			await file.ReadExactlyAsync(magic, token);
			Assert.True(magic.AsSpan().SequenceEqual("ZSB1"u8));
		}
		else
			Assert.Null(result.Snapshot);

		var deferred = result.ReadAsync("sales", token);
		await result.DisposeAsync();
		await Assert.ThrowsAsync<ObjectDisposedException>(() => deferred.CountAsync(token).AsTask());

		async Task<long> CountAsync(string name)
		{
			long count = 0;

			await foreach(var batch in result.ReadAsync(name, token))
				count += batch.Rows.Length;

			return count;
		}
	}

	[Fact]
	public async Task RefusesIncompleteCalculationAndPreservesTheCandidateForCleanup()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		var input = new ReportExecutor.Input([ReportExecutor.Input.Slot.From("orders", Repeat(2)), ReportExecutor.Input.Slot.From("none", Repeat(0))])
		{
			Calculate = async (_, inputs, cancellation) =>
			{
				await inputs[0].Batches.FirstAsync(cancellation);
				return DatasetReader.Create(_schema, new[] { Repeat(1) }.ToAsyncEnumerable());
			},
		};
		await Assert.ThrowsAsync<InvalidDataException>(() => ReportExecutor.ExecuteAsync(CreateReport(), input, store, _key, "stores", 1, token).AsTask());
		Assert.Equal(_key, Assert.Single(await store.ScanAsync(_key.WorkspaceId, token).ToListAsync(token)));
		Assert.Single(_home.GetFiles("*.bin", SearchOption.AllDirectories));
		await store.DeleteAsync(_key, token);
	}

	[Fact]
	public async Task BindingFailurePrecedesBothStorageAndSourceOpening()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		var input = new ReportExecutor.Input([new("orders", _schema, _ => throw new InvalidOperationException())]);
		await Assert.ThrowsAsync<ArgumentException>(() => ReportExecutor.ExecuteAsync(CreateReport(), input, store, _key, "stores", 1, token).AsTask());
		Assert.Empty(_home.GetFileSystemInfos());
	}

	[Fact]
	public async Task InvalidCompressionDoesNotCreateACandidate()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		var input = new ReportExecutor.Input { Compression = new("GZip", 0) };
		await Assert.ThrowsAsync<ArgumentException>(() => ReportExecutor.ExecuteAsync(CreateBuilder().Build(), input, store, _key, "static", 1, token).AsTask());
		Assert.Empty(_home.GetFileSystemInfos());
	}

	[Fact]
	public async Task StaticReportCreatesAZeroPartSnapshot()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new FileSnapshotStore(_home.FullName);
		await using var result = await ReportExecutor.ExecuteAsync(CreateBuilder().Build(), new(), store, _key, "static", 1, token);
		Assert.Empty(result.Results);
		Assert.Equal("owner", Assert.Single(_home.GetFiles("*", SearchOption.AllDirectories)).Name);
	}
	#endregion

	#region 辅助方法
	private static RecordBatch Repeat(int rows) => new(_schema, [.. Enumerable.Repeat<ImmutableArray<object?>>([1L, "A"], rows)]);

	private static ReportDefinition.Builder CreateBuilder()
	{
		var builder = ReportDefinition.CreateBuilder("daily", "Daily", "en-US", ReportDefinition.CurrentVersion);
		var title = new ComponentDefinition.TextBox("title", new(0, 0, 10, 10), new ReportValue<string>.Literal("Daily"));
		builder.Sections.Add(new("main", new(100, 100), new(50, [title])));
		return builder;
	}

	private static ReportDefinition CreateReport()
	{
		var builder = CreateBuilder();
		builder.Datasets.Add(new("sales", new DatasetBinding.Supplied("orders"), _schema));
		builder.Datasets.Add(new("review", new DatasetBinding.Supplied("orders"), _schema));
		builder.Datasets.Add(new("empty", new DatasetBinding.Supplied("none"), _schema));
		builder.Calculations.Add(new("total", new("local/total", 1), [new("values", "review"), new("empty", "empty")],
			[new("region")], [new("amount", AggregateFunction.Sum)], _schema));
		return builder.Build();
	}
	#endregion

	#region 资源释放
	public void Dispose() => _home.Delete(true);
	#endregion
}
