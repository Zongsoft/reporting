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
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

partial class SnapshotTransferTests
{
	#region 查询宿主
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task RebindsLocalApprovalsAndPreparesEachUseExactlyOnce(bool persist)
	{
		var token = TestContext.Current.CancellationToken;
		var original = new Queries();
		var plan = original.Compile();
		var current = new Queries();
		var store = new Store();
		int resolutions = 0, authorizations = 0, opened = 0;

		var host = new QueryHost(current.Catalog, [new(current, "1")], (entry, arguments, _) =>
		{
			authorizations++;
			Assert.Same(entry.Descriptor.Parameters[0], Assert.Single(arguments).Parameter);
			Assert.Equal("east", arguments[0].Value);
			return ValueTask.FromResult(true);
		}, async (entry, rule, cancellation) =>
		{
			await Task.Yield();
			cancellation.ThrowIfCancellationRequested();
			Assert.Same(current.Shared, entry);
			return new(rule, ++resolutions * 10L);
		});

		var input = current.Input(host, () =>
		{
			Assert.Equal(3, current.Validated.Count);
			Assert.Equal(2, resolutions);
			opened++;
		});

		await using var result = persist ?
			await ReportExecutor.ExecuteAsync(plan, input, store, store.Key, "sales", 3, token) :
			await ReportExecutor.ExecuteAsync(plan, input, token);

		Assert.Equal(1, opened);
		Assert.Equal(6, authorizations);
		Assert.Equal(2, resolutions);
		Assert.Equal([3L, 2L, 1L], current.Remaining);
		Assert.Equal(["supplied", "direct", "first", "second"], result.Results.Select(item => item.Name));
		Assert.Equal("east", await ValueAsync("direct"));
		Assert.Equal("10", await ValueAsync("first"));
		Assert.Equal("20", await ValueAsync("second"));
		Assert.Equal("10", await ValueAsync("first"));
		Assert.Equal(3, current.Opens);
		Assert.Equal(input.Limits.WorkingBytes, current.Budget!.Available);
		Assert.Throws<InvalidOperationException>(() => current.Validated[1].GetInputs(original.Shared));

		async Task<object?> ValueAsync(string name) => Assert.Single((await result.ReadAsync(name, token).SingleAsync(token)).Rows)[0];
	}

	[Theory]
	[InlineData("denied")]
	[InlineData("resolver")]
	[InlineData("invalid")]
	[InlineData("drift")]
	[InlineData("wrongDriver")]
	[InlineData("unavailable")]
	[InlineData("cancel")]
	[InlineData("budget")]
	public async Task QueryPreflightFailureDoesNotCreateOrOpen(string reason)
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var plan = new Queries().Compile();
		var current = new Queries(reason == "drift" ? 2 : 1);
		var store = new Store();
		int resolutions = 0, allowed = 0, slots = 0;
		QueryHost.Driver[] drivers = [new(current, reason == "wrongDriver" ? "2" : "1")];
		QueryHost.Authorizer authorize = (_, _, _) => ValueTask.FromResult(++allowed != 3 || reason != "denied");
		var host = reason == "unavailable" ? new QueryHost(current.Catalog, drivers, authorize) :
			new QueryHost(current.Catalog, drivers, authorize, async (_, rule, _) =>
			{
				if(++resolutions == 2)
				{
					if(reason == "resolver")
						throw new IOException();
					if(reason == "cancel")
						await stop.CancelAsync();
					if(reason == "invalid")
						return new(new(rule.Key, rule.Revision, rule.Output), 1L);
				}

				return new(rule, 1L);
			});

		var input = current.Input(host, () => slots++, reason == "budget" ? 1 : 16 * 1024 * 1024);
		var error = await Record.ExceptionAsync(() => ReportExecutor.ExecuteAsync(plan, input, store, store.Key, "sales", 1, stop.Token).AsTask());

		Assert.IsType(reason switch
		{
			"denied" => typeof(UnauthorizedAccessException),
			"resolver" => typeof(IOException),
			"cancel" => typeof(OperationCanceledException),
			"invalid" => typeof(ArgumentException),
			"budget" => typeof(InsufficientMemoryException),
			_ => typeof(InvalidOperationException),
		}, error);

		Assert.Equal(0, slots);
		Assert.Equal(0, store.Creates);
		Assert.Equal(0, current.Opens);

		if(reason == "denied")
			Assert.Equal(1, resolutions);
		if(reason is "drift" or "wrongDriver" or "unavailable")
			Assert.Equal(0, allowed);
	}

	[Fact]
	public async Task RevocationBetweenValidationAndOpeningStopsTheDriver()
	{
		var token = TestContext.Current.CancellationToken;
		var current = new Queries();
		var plan = current.Compile();
		int requests = 0;
		var host = new QueryHost(current.Catalog, [new(current, "1")],
			(_, _, _) => ValueTask.FromResult(++requests <= 3), (_, rule, _) => ValueTask.FromResult(new SharedDatasetBinder.HostValue(rule, 1L)));

		var input = current.Input(host, () => { });
		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ReportExecutor.ExecuteAsync(plan, input, token).AsTask());
		Assert.Equal(4, requests);
		Assert.Equal(0, current.Opens);
		Assert.Equal(input.Limits.WorkingBytes, current.Budget!.Available);
	}

	[Theory]
	[InlineData("resolver")]
	[InlineData("cancel")]
	[InlineData("abandon")]
	public async Task QueryPreparationReleasesOnlyItsOwnReservations(string reason)
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var current = new Queries();
		int resolutions = 0;
		var host = new QueryHost(current.Catalog, [new(current, "1")], (_, _, _) => ValueTask.FromResult(true),
			async (_, rule, _) =>
			{
				if(++resolutions == 2)
				{
					if(reason == "resolver")
						throw new IOException();
					if(reason == "cancel")
						await stop.CancelAsync();
				}

				return new(rule, 1L);
			});

		var input = current.Input(host, () => Assert.Fail());
		var context = new ReportExecutor.Context(current.Compile(), input);
		var budget = context.Budget;

		using(context)
		{
			Assert.True(budget.TryReserve(37));
			var task = context.PrepareAsync(stop.Token).AsTask();

			if(reason == "abandon")
			{
				// 已完成准备，创建存储前退出。预留随上下文退出而归还。
				await task;
				Assert.True(budget.Available < input.Limits.WorkingBytes - 37);
			}
			else
			{
				if(reason == "resolver")
					await Assert.ThrowsAsync<IOException>(() => task);
				else
					await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);

				Assert.Equal(input.Limits.WorkingBytes - 37, budget.Available);
			}
		}

		Assert.Equal(2, resolutions);
		Assert.Equal(input.Limits.WorkingBytes - 37, budget.Available);
		budget.Release(37);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ConcurrentHostsIsolateArgumentsBudgetsAndCancellation(bool persist)
	{
		var token = TestContext.Current.CancellationToken;
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
		var plan = new Queries().Compile();
		var east = new Queries();
		var west = new Queries();
		var first = new Store();
		var second = new Store();
		var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int waiting = 0;

		var left = ExecuteAsync(east, first, "east", 10, stop.Token);
		var right = ExecuteAsync(west, second, "west", 20, token);

		try
		{
			await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
			await stop.CancelAsync();
		}
		finally
		{
			resume.TrySetResult();
		}

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
		await using var result = await right;
		Assert.Equal(1, east.Opens);
		Assert.Equal(3, west.Opens);
		Assert.NotSame(east.Budget, west.Budget);
		Assert.Equal(16 * 1024 * 1024, east.Budget!.Available);
		Assert.Equal(16 * 1024 * 1024, west.Budget!.Available);
		Assert.Equal(10L, east.Validated[1].GetInputs(east.Shared)[0].Value);
		Assert.Equal("west", await ValueAsync("direct"));
		Assert.Equal("20", await ValueAsync("first"));
		Assert.Equal("21", await ValueAsync("second"));
		Assert.Equal(0, first.Seals);
		Assert.Equal(persist ? 1 : 0, second.Seals);
		Assert.Equal(persist ? 1 : 0, first.Disposals);
		Assert.Equal(persist ? 1 : 0, second.Disposals);

		async Task<object?> ValueAsync(string name) => Assert.Single((await result.ReadAsync(name, token).SingleAsync(token)).Rows)[0];

		Task<ReportExecutor.Result> ExecuteAsync(Queries current, Store store, string region, long tenant, CancellationToken cancellation)
		{
			int checks = 0;
			var host = new QueryHost(current.Catalog, [new(current, "1")], async (entry, arguments, currentToken) =>
			{
				Assert.Equal(region, Assert.Single(arguments).Value);

				// 三次预检和直接查询已经结束，两个宿主均暂停在首个共享查询的打开前。
				if(++checks == 5)
				{
					Assert.Same(current.Shared, entry);
					if(Interlocked.Increment(ref waiting) == 2)
						ready.SetResult();

					await resume.Task.WaitAsync(currentToken);
				}

				return true;
			}, (_, rule, _) => ValueTask.FromResult(new SharedDatasetBinder.HostValue(rule, tenant++)));

			var input = current.Input(host, () => { }, region: region);
			return persist ?
				ReportExecutor.ExecuteAsync(plan, input, store, store.Key, "sales", 3, cancellation).AsTask() :
				ReportExecutor.ExecuteAsync(plan, input, cancellation).AsTask();
		}
	}
	#endregion

	#region 查询测试驱动
	private sealed class Queries : IQueryDriver
	{
		private readonly QueryCatalog.Entry _direct;

		internal Queries(int revision = 1)
		{
			var source = new QueryCatalog.Source(new("sales", 3), "catalog", this.Name, "1");
			var digest = Common.Checksum.Compute("SHA256", "approved"u8);
			var request = new QueryRequest.Command("daily");
			var shared = SharedDatasetDefinition.CreateBuilder("daily", "Daily", _schema)
				.From("sales", this.Name, request)
				.Map("name", new("region", FieldType.String, false))
				.FromHost("tenant", "scope")
				.Constant("channel", FieldType.String, "retail").Build();
			var target = new QueryDescriptor([new("tenant", FieldType.Int64, false), new("channel", FieldType.String, false), new("name", FieldType.String, false)], _schema);
			Assert.True(SharedDatasetBinder.TryCreate(shared, target, [new("scope", revision, target.Parameters[0])], out var binder, out _));
			this.Shared = QueryCatalog.Entry.ForShared(new("daily", 2), source, "S42", request, binder, digest);
			_direct = QueryCatalog.Entry.ForQuery(source, "D3", new QueryRequest.Command("public"), shared.Descriptor, digest);
			this.Catalog = new([this.Shared, _direct]);
		}

		internal QueryCatalog Catalog { get; }
		internal QueryCatalog.Entry Shared { get; }
		internal List<QueryContext> Validated { get; } = [];
		internal List<long> Remaining { get; } = [];
		internal DatasetExecutor.Budget? Budget { get; private set; }
		internal int Opens { get; private set; }
		public string Name => "orders";

		internal ReportPlan Compile()
		{
			var token = TestContext.Current.CancellationToken;
			var builder = ReportSamples.Create();
			builder.Parameters.Add(new("region", "Region", FieldType.String, true, false));
			builder.Sources.Add(new("db", this.Name, "sales"));
			builder.Datasets.Add(new("supplied", new DatasetBinding.Supplied("slot"), _schema));
			builder.Datasets.Add(new("direct", new DatasetBinding.Query("db", _direct.Request, [new("region", "region")]), _schema));
			builder.Datasets.Add(new("first", new DatasetBinding.Shared("daily", 2, [new("region", "region")]), _schema));
			builder.Datasets.Add(new("second", builder.Datasets[2].Binding, _schema));
			var report = builder.Build();
			return ReportCompiler.Compile(report, new(this.Catalog.Resolve(report, token)), token).Plan!;
		}

		internal ReportExecutor.Input Input(QueryHost host, Action opened, long bytes = 16 * 1024 * 1024, string region = "east")
		{
			var slot = ReportExecutor.Input.Slot.FromReader("slot", _schema, (limits, cancellation) =>
			{
				this.Budget = limits.Budget;
				opened();
				Assert.Equal(4, limits.MaxRows);
				return ValueTask.FromResult(DatasetReader.FromRows(_schema, limits, _ => new[] { "data" }, value => [value]));
			});

			return new([slot], new Dictionary<string, object?> { ["region"] = region })
			{
				Host = host,
				Limits = new() { MaxTotalRows = 4, WorkingBytes = bytes },
			};
		}

		public void Validate(QueryContext context)
		{
			if(context.ApprovalId == "S42")
			{
				var inputs = context.GetInputs(this.Shared);
				Assert.Equal("retail", inputs[1].Value);
				Assert.Equal(Assert.Single(context.Arguments).Value, inputs[2].Value);
				Assert.Same(this.Shared.Binder!.Target.Parameters[0], inputs[0].Parameter);
			}
			else
				Assert.Equal(context.Arguments, context.GetInputs(_direct));

			this.Validated.Add(context);
		}

		public ValueTask<DatasetReader> OpenAsync(QueryContext context, DatasetReader.Limits limits, CancellationToken cancellation = default)
		{
			Assert.Same(this.Validated[this.Opens++], context);
			this.Remaining.Add(limits.MaxRows);
			var inputs = context.GetInputs(context.ApprovalId == "S42" ? this.Shared : _direct);
			return ValueTask.FromResult(DatasetReader.FromRows(context.Schema, limits,
				_ => new[] { inputs[0].Value!.ToString()! }, value => [value]));
		}
	}
	#endregion
}
