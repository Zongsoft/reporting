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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime.Snapshots;
using Zongsoft.Reporting.Storages.Snapshots;

namespace Zongsoft.Reporting.Storages.Tests.Snapshots;

public class RegionalDailyTests : IDisposable
{
	private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("regional-daily-");

	[Theory]
	[InlineData("rptj", true)]
	[InlineData("rptj", false)]
	[InlineData("rptx", true)]
	[InlineData("rptx", false)]
	public async Task AggregatesEachSideBeforeMatchingAndReplaysWithoutReopening(string extension, bool persist)
	{
		var token = TestContext.Current.CancellationToken;
		var plan = await CompileAsync(extension, token);
		var actual = new RecordBatch(plan.Definition.Datasets["actual"].Schema, [["西", 20m], ["东", 40m], ["北", 0m], ["东", 60m]]);
		var target = new RecordBatch(plan.Definition.Datasets["target"].Schema, [[30m, "东"], [10m, "南"], [65m, "东"], [0m, "北"]]);
		int opens = 0;

		var input = new ReportExecutor.Input([Slot("actualRows", actual), Slot("targetRows", target)])
		{
			Limits = new() { BatchRows = 1, MaxGroups = 4, MaxTotalRows = 12 },
		};

		var key = new ISnapshotStore.Key(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid());
		await using var result = persist ?
			await ReportExecutor.ExecuteAsync(plan, input, new FileSnapshotStore(_home.FullName), key, "daily", 1, token) :
			await ReportExecutor.ExecuteAsync(plan, input, token);

		Assert.Equal([4L, 4L, 4L], result.Results.Select(item => item.RowCount));
		Assert.Equal(persist, result.Snapshot != null);

		for(int i = 0; i < 2; i++)
		{
			var batches = await result.ReadAsync("comparison", token).ToArrayAsync(token);
			Assert.Equal(4, batches.Length);
			Assert.Equal("预算缺口", batches[0].Schema.Fields[3].Label);
			Assert.Equal(["东", 100m, 95m, 5m], Assert.Single(batches[0].Rows));
			Assert.Equal(["北", 0m, 0m, 0m], Assert.Single(batches[1].Rows));
			Assert.Equal(["南", null, 10m, null], Assert.Single(batches[2].Rows));
			Assert.Equal(["西", 20m, null, null], Assert.Single(batches[3].Rows));
		}

		Assert.Equal(2, opens);

		ReportExecutor.Input.Slot Slot(string name, RecordBatch batch) =>
			ReportExecutor.Input.Slot.FromReader(name, batch.Schema, (limits, _) =>
			{
				Interlocked.Increment(ref opens);
				return ValueTask.FromResult(DatasetReader.FromRows(batch.Schema, limits, _ => batch.Rows, static row => row));
			});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task EmptyInputsKeepTheSchemaAndMissingSidesStayNull(bool empty)
	{
		var token = TestContext.Current.CancellationToken;
		var plan = await CompileAsync("rptj", token);
		var left = ReportExecutor.Input.Slot.From("actualRows", new(plan.Definition.Datasets["actual"].Schema, []));
		var right = ReportExecutor.Input.Slot.From("targetRows", new(plan.Definition.Datasets["target"].Schema, empty ? [] : [[0m, "A"]]));
		var key = new ISnapshotStore.Key(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid());
		var input = new ReportExecutor.Input([left, right]) { Limits = new() { MaxGroups = empty ? 0 : 1 } };
		await using var file = await ReportExecutor.ExecuteAsync(plan, input, new FileSnapshotStore(_home.FullName), key, "daily", 1, token);
		await using var memory = await ReportExecutor.ExecuteAsync(plan, input, token);
		Assert.Equal(memory.Results[2].Schema, file.Results[2].Schema);
		Assert.Equal(empty ? 0L : 1L, file.Results[2].RowCount);
		var rows = (await memory.ReadAsync("comparison", token).SingleAsync(token)).Rows;

		if(empty)
			Assert.Empty(rows);
		else
			Assert.Equal(["A", null, 0m, null], Assert.Single(rows));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task InterruptedInputOrExhaustedGroupLimitCannotDeliverAResult(bool cancel)
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var plan = await CompileAsync("rptx", stop.Token);
		var actual = ReportExecutor.Input.Slot.From("actualRows", new(plan.Definition.Datasets[0].Schema, [["A", 1m]]));
		var schema = plan.Definition.Datasets[1].Schema;
		var target = ReportExecutor.Input.Slot.FromReader("targetRows", schema, (limits, _) =>
			ValueTask.FromResult(DatasetReader.FromRows(schema, limits, _ => new[] { "B" }, unit =>
			{
				if(cancel)
					stop.Cancel();

				return [2m, unit];
			})));

		var input = new ReportExecutor.Input([actual, target]) { Limits = new() { MaxGroups = 1 } };
		var key = new ISnapshotStore.Key(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid());
		var task = ReportExecutor.ExecuteAsync(plan, input, new FileSnapshotStore(_home.FullName), key, "daily", 1, stop.Token).AsTask();

		if(cancel)
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
		else
			await Assert.ThrowsAsync<InvalidDataException>(() => task);
	}

	private static async Task<ReportPlan> CompileAsync(string extension, CancellationToken cancellation)
	{
		await using var file = typeof(RegionalDailyTests).Assembly.GetManifestResourceStream("regionalDaily." + extension)!;
		var source = await ReportDefinitionReader.ReadAsync(file, cancellation);
		Assert.True(source.Succeeded);
		return ReportCompiler.Compile(source.Definition, new(functions: [ReportCompiler.Dependencies.Function.Compare]), cancellation).Plan!;
	}

	public void Dispose() => _home.Delete(true);
}
