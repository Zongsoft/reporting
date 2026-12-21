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

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

partial class SnapshotTransferTests
{
	#region 计划复用
	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public async Task ConcurrentExecutionsKeepInputsResultsAndCancellationSeparate(bool persist, bool cancel)
	{
		var token = TestContext.Current.CancellationToken;
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
		var plan = CreatePlan();
		var east = new Store();
		var west = new Store();
		var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int opened = 0;

		// 两次执行均已封存第一份正文，在第二个槽的打开处交错。
		var first = ExecuteAsync("east", east, stop.Token);
		var second = ExecuteAsync("west", west, token);

		try
		{
			await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);

			if(cancel)
				await stop.CancelAsync();
		}
		finally
		{
			resume.TrySetResult();
		}

		if(cancel)
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
		else
			await VerifyAsync(await first, "east", east);

		await VerifyAsync(await second, "west", west);

		Assert.Equal(2, opened);
		Assert.Equal(persist ? 1 : 0, east.Creates);
		Assert.Equal(persist ? 1 : 0, east.Disposals);
		Assert.Equal(persist && !cancel ? 1 : 0, east.Seals);
		Assert.Equal(persist ? 1 : 0, west.Creates);
		Assert.Equal(persist ? 1 : 0, west.Disposals);
		Assert.Equal(persist ? 1 : 0, west.Seals);

		Task<ReportExecutor.Result> ExecuteAsync(string region, Store store, CancellationToken cancellation)
		{
			var rows = ReportExecutor.Input.Slot.From("rows", new RecordBatch(_schema, [[region]]));
			var note = new ReportExecutor.Input.Slot("note", _schema, async current =>
			{
				if(Interlocked.Increment(ref opened) == 2)
					ready.SetResult();

				await resume.Task.WaitAsync(current);
				var batch = new RecordBatch(_schema, [[region + "-note"]]);
				return DatasetReader.Create(_schema, new[] { batch }.ToAsyncEnumerable());
			});

			var input = new ReportExecutor.Input([note, rows], new Dictionary<string, object?> { ["region"] = region })
			{
				Limits = new() { MaxTotalRows = 2 },
			};

			return persist ?
				ReportExecutor.ExecuteAsync(plan, input, store, store.Key, "sales", 1, cancellation).AsTask() :
				ReportExecutor.ExecuteAsync(plan, input, cancellation).AsTask();
		}

		async Task VerifyAsync(ReportExecutor.Result result, string region, Store store)
		{
			await using var owned = result;
			Assert.Equal(plan.ResultNames, result.Results.Select(item => item.Name));

			if(persist)
			{
				Assert.Equal(store.Key.SnapshotId, result.Snapshot!.SnapshotId);
				Assert.Equal(2, store.Attempts);
			}
			else
				Assert.Null(result.Snapshot);

			foreach(var name in new[] { "data", "notes", "copy", "data" })
			{
				var batch = await result.ReadAsync(name, token).SingleAsync(token);
				Assert.Equal(name == "notes" ? region + "-note" : region, Assert.Single(batch.Rows)[0]);
			}
		}
	}
	#endregion

	#region 计划预检
	[Fact]
	public async Task RejectsInvalidPlanInputsBeforeOpeningTheFirstSlotOrCreatingACandidate()
	{
		var token = TestContext.Current.CancellationToken;
		var plan = CreatePlan();
		var store = new Store();
		int opened = 0;
		var rows = new ReportExecutor.Input.Slot("rows", _schema, OpenAsync);
		var note = new ReportExecutor.Input.Slot("note", _schema, OpenAsync);
		var renamed = new ResultSchema([new("text", "Other", FieldType.String, false, FieldRole.Detail)]);
		var parameters = new Dictionary<string, object?> { ["region"] = "east" };

		await RejectAsync(new([rows], parameters));
		await RejectAsync(new([rows, new("Note", _schema, OpenAsync)], parameters));
		await RejectAsync(new([rows, new("note", renamed, OpenAsync)], parameters));
		await RejectAsync(new([rows, note, new("other", _schema, OpenAsync)], parameters));
		await RejectAsync(new([rows, note]));
		await RejectAsync(new([rows, note], new Dictionary<string, object?> { ["region"] = null }));
		await RejectAsync(new([rows, note], new Dictionary<string, object?> { ["Region"] = "east" }));
		await RejectAsync(new([rows, note], parameters) { Limits = new() { MaxBatches = 0 } });
		await RejectAsync(new([rows, note], parameters) { Compression = new("GZip", 0) });

		var input = new ReportExecutor.Input([rows, note], parameters);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			ReportExecutor.ExecuteAsync(plan, input, store, store.Key, "sales", 1, new CancellationToken(true)).AsTask());

		await Assert.ThrowsAsync<InvalidDataException>(() =>
			ReportExecutor.ExecuteAsync(plan, input, store, store.Key, new string('a', SnapshotManifest.Index.MAXIMUM_LENGTH + 1), 1, token).AsTask());

		Assert.Equal(0, opened);
		Assert.Equal(0, store.Creates);

		ValueTask<DatasetReader> OpenAsync(CancellationToken cancellation)
		{
			opened++;
			throw new InvalidOperationException();
		}

		Task RejectAsync(ReportExecutor.Input invalid) => Assert.ThrowsAnyAsync<ArgumentException>(() =>
			ReportExecutor.ExecuteAsync(plan, invalid, store, store.Key, "sales", 1, token).AsTask());
	}
	#endregion

	#region 辅助方法
	private static ReportPlan CreatePlan()
	{
		var builder = Report().ToBuilder();
		builder.Parameters.Add(new("region", "Region", FieldType.String, true, false));
		builder.Datasets.Add(new("notes", new DatasetBinding.Supplied("note"), _schema));

		var result = ReportCompiler.Compile(builder.Build(), cancellation: TestContext.Current.CancellationToken);
		Assert.True(result.Succeeded);
		return result.Plan!;
	}
	#endregion
}
