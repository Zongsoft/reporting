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

using System.Reflection;
using System.Security.Claims;
using System.Security.Principal;

using Zongsoft.Data;
using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Data.Drivers;

public class ServiceQueryDriverTests
{
	#region 服务授权
	[Theory]
	[InlineData("detail")]
	[InlineData("group")]
	[InlineData("count")]
	public async Task ExecutesTheApprovedServiceOperationAfterAuthorizationAndScopeFiltering(string operation)
	{
		var token = TestContext.Current.CancellationToken;
		using var scope = new Scope();
		var service = new Service();
		var entry = Entry(operation);
		var binding = Bind(entry, service, operation, () => new Zongsoft.Data.Condition("Site", 17));
		var driver = new ServiceQueryDriver([binding], scope.Reader, true);
		var catalog = new QueryCatalog([entry]);
		var host = new QueryHost(catalog, [new(driver, "v1")], (item, _, _) =>
		{
			Assert.Same(entry, item);
			service.Events.Add("entry");
			return ValueTask.FromResult(true);
		});
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("source", driver.Name, "sites"));
		builder.Datasets.Add(new("result", new DatasetBinding.Query("source", entry.Request), entry.Descriptor.Schema));
		var definition = builder.Build();
		var plan = ReportCompiler.Compile(definition, new(catalog.Resolve(definition, token)), token).Plan!;

		await using var result = await ReportExecutor.ExecuteAsync(plan, new() { Host = host }, token);
		var batch = await result.ReadAsync("result", token).SingleAsync(token);

		Assert.Equal(["entry", "entry", "authorize", "filter", operation], service.Events);
		Assert.Equal(operation == "detail" ? 42L : 1L, Assert.Single(batch.Rows)[0]);
		Assert.Equal(operation == "count" ? 0 : 1, service.Closed);
		Assert.Same(scope.Reader, service.Principal);
	}

	[Theory]
	[InlineData("detail")]
	[InlineData("group")]
	[InlineData("count")]
	public async Task ServiceCanRejectEachActionAfterSuccessfulPreflight(string operation)
	{
		var token = TestContext.Current.CancellationToken;
		using var scope = new Scope();
		var service = new Service { Denied = true };
		var entry = Entry(operation);
		var driver = new ServiceQueryDriver([Bind(entry, service, operation, () => new Zongsoft.Data.Condition("Site", 17))], scope.Reader, true);
		var context = Context(entry);
		driver.Validate(context);
		await using var reader = await driver.OpenAsync(context, new(10, 2, 10, 1024), token);
		Assert.Empty(service.Events);

		await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());

		Assert.Equal(["authorize"], service.Events);
		Assert.False(reader.TryGetCompletion(out _));
	}

	[Theory]
	[InlineData("detail")]
	[InlineData("group")]
	[InlineData("count")]
	public async Task RejectsAnEmptyScopeAndAChangedWorkerIdentityBeforeServiceAccess(string operation)
	{
		var token = TestContext.Current.CancellationToken;
		var previous = Thread.CurrentPrincipal;

		using(var scope = new Scope())
		{
			var service = new Service();
			var entry = Entry(operation);
			var context = Context(entry);
			ICondition? condition = null;
			var binding = Bind(entry, service, operation, () => condition);
			var driver = new ServiceQueryDriver([binding], scope.Reader, true);

			Assert.Throws<UnauthorizedAccessException>(() => driver.Validate(context));
			condition = ConditionCollection.And();
			Assert.Throws<UnauthorizedAccessException>(() => driver.Validate(context));
			condition = Condition.In("Site", Array.Empty<int>());
			Assert.Throws<UnauthorizedAccessException>(() => driver.Validate(context));

			condition = new Zongsoft.Data.Condition("Site", 17);
			driver.Validate(context);
			Assert.Throws<InvalidOperationException>(() => driver.Validate(Context(Entry(operation))));
			await using var reader = await driver.OpenAsync(context, new(10, 2, 10, 1024), token);

			Thread.CurrentPrincipal = new ClaimsPrincipal(new ClaimsIdentity("worker"));
			Assert.Throws<UnauthorizedAccessException>(() => driver.Validate(context));
			await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());
			Assert.Empty(service.Events);
		}

		Assert.Same(previous, Thread.CurrentPrincipal);
	}
	#endregion

	#region 受控取消
	[Theory]
	[InlineData("detail")]
	[InlineData("group")]
	public async Task WaitsForInFlightServicePreparationAndClosesBeforeReportingCancellation(string operation)
	{
		var token = TestContext.Current.CancellationToken;
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
		using var scope = new Scope();
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var service = new Service { Gate = gate.Task };
		var entry = Entry(operation);
		var binding = Bind(entry, service, operation, () => new Zongsoft.Data.Condition("Site", 17));
		Assert.Throws<ArgumentException>(() => new ServiceQueryDriver([binding], scope.Reader));

		var driver = new ServiceQueryDriver([binding], scope.Reader, true);
		await using var reader = await driver.OpenAsync(Context(entry), new(10, 2, 10, 1024), token);
		await using var iterator = reader.ReadAsync(stop.Token).GetAsyncEnumerator(stop.Token);
		var moving = iterator.MoveNextAsync().AsTask();

		try
		{
			Assert.Equal(["authorize"], service.Events);
			await stop.CancelAsync();
			Assert.False(moving.IsCompleted);
			Assert.Equal(0, service.Closed);
		}
		finally
		{
			gate.TrySetResult();
		}

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => moving.WaitAsync(token));
		Assert.False(reader.TryGetCompletion(out _));
		Assert.Equal(1, service.Closed);
		Assert.Equal(["authorize", "filter", operation], service.Events);
	}
	#endregion

	#region 辅助方法
	private static QueryCatalog.Entry Entry(string operation)
	{
		var source = new QueryCatalog.Source(new("sites", 3), "local", "DataService", "v1");
		var schema = new ResultSchema([new("value", "Value", FieldType.Int64, false, FieldRole.Measure)]);
		return QueryCatalog.Entry.ForQuery(source, "approved", new QueryRequest.Command(operation), new([], schema), Checksum.Compute("SHA256", "fixed"u8));
	}

	private static QueryContext Context(QueryCatalog.Entry entry) =>
		new(new("result", new DatasetBinding.Query("source", entry.Request), entry.Descriptor.Schema), entry, [], []);

	private static ServiceQueryDriver.Binding Bind(QueryCatalog.Entry entry, Service service, string operation, Func<ICondition?> criteria)
	{
		var grouping = Grouping.Group("Site").Count("Id", "Total");
		Sorting[] order = [Sorting.Ascending("Id")];
		var binding = operation switch
		{
			"detail" => ServiceQueryDriver.Binding.Select(entry, service, _ => criteria(), "Id", order, item => [item.Id]),
			"group" => ServiceQueryDriver.Binding.Group<Group>(entry, service, _ => criteria(), () => grouping, [], item => [item.Total]),
			_ => ServiceQueryDriver.Binding.Aggregate<long>(entry, service, _ => criteria(), DataAggregate.Count("Id")),
		};

		// 登记后修改调用方对象，服务仍只能收到已核实的投影、分组和排序。
		order[0] = Sorting.Descending("Id");
		grouping.Filter = Condition.Equal("Site", 99);
		grouping.Sum("Id", "Other");
		return binding;
	}
	#endregion

	#region 测试服务
	private sealed class Scope : IDisposable
	{
		private readonly IPrincipal? _previous = Thread.CurrentPrincipal;
		internal Scope() => Thread.CurrentPrincipal = this.Reader;
		internal ClaimsPrincipal Reader { get; } = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "reader")], "site"));
		public void Dispose() => Thread.CurrentPrincipal = _previous;
	}

	private sealed class Row(long id)
	{
		internal long Id { get; } = id;
	}

	private sealed class Group(long total)
	{
		internal long Total { get; } = total;
	}

	private sealed class Service : DataServiceBase<Row>
	{
		internal Service() : base("Rows", new Provider()) => this.DataAccess = DispatchProxy.Create<IDataAccess, Access>();

		public override ClaimsPrincipal Principal => (ClaimsPrincipal)Thread.CurrentPrincipal!;
		internal List<string> Events { get; } = [];
		internal bool Denied { get; init; }
		internal Task? Gate { get; init; }
		internal int Closed { get; private set; }

		protected override async ValueTask AuthorizeAsync(DataServiceMethod method, IDataOptions options, CancellationToken cancellation)
		{
			this.Events.Add("authorize");
			if(this.Denied)
				throw new UnauthorizedAccessException();

			if(this.Gate != null)
				await this.Gate;

			Assert.Equal("reader", this.Principal.Identity!.Name);
			Assert.Equal(!method.IsSelect, cancellation.CanBeCanceled);
		}

		protected override ValueTask<ICondition> OnValidateAsync(DataServiceMethod method, ICondition criteria, IDataOptions options, CancellationToken cancellation)
		{
			this.Events.Add("filter");
			return ValueTask.FromResult<ICondition>(criteria & new Zongsoft.Data.Condition("Owner", this.Principal.Identity!.Name));
		}

		protected override IAsyncEnumerable<Row> OnSelectAsync(ICondition criteria, ISchema schema, Paging paging,
			Sorting[] sortings, DataSelectOptions options, CancellationToken cancellation)
		{
			this.Events.Add("detail");
			Assert.Same(Paging.Disabled, paging);
			Assert.Equal(Sorting.Ascending("Id"), Assert.Single(sortings));
			return this.Rows(Filter(criteria));
		}

		protected override IAsyncEnumerable<T> OnSelectAsync<T>(Grouping grouping, ICondition criteria, ISchema schema, Paging paging,
			Sorting[] sortings, DataSelectOptions options, CancellationToken cancellation)
		{
			this.Events.Add("group");
			Assert.Same(Paging.Disabled, paging);
			Assert.Null(schema);
			Assert.Null(grouping.Filter);
			Assert.Equal("Site", Assert.Single(grouping.Keys).Name);
			Assert.Equal("Total", Assert.Single(grouping.Aggregates).Alias);
			return this.Rows(new[] { (T)(object)new Group(Filter(criteria).Length) });
		}

		protected override ValueTask<T?> OnAggregateAsync<T>(DataAggregate aggregate, ICondition criteria, DataAggregateOptions options,
			CancellationToken cancellation) where T : struct
		{
			this.Events.Add("count");
			Assert.Equal(DataAggregateFunction.Count, aggregate.Function);
			return ValueTask.FromResult<T?>((T)(object)Filter(criteria).LongLength);
		}

		private static Row[] Filter(ICondition criteria)
		{
			(int Site, string Owner, long Id)[] rows = [(17, "reader", 42L), (17, "other", 43L), (18, "reader", 44L)];
			return [.. rows.Where(row => Equals(row.Site, criteria.Find("Site").Value) &&
				Equals(row.Owner, criteria.Find("Owner").Value)).Select(row => new Row(row.Id))];
		}

		private async IAsyncEnumerable<T> Rows<T>(T[] rows)
		{
			try
			{
				await Task.Yield();

				foreach(var item in rows)
					yield return item;
			}
			finally
			{
				this.Closed++;
			}
		}
	}

	private sealed class Provider : IServiceProvider
	{
		public object? GetService(Type serviceType) => null;
	}

	public class Access : DispatchProxy, ISchemaParser
	{
		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
			targetMethod!.Name == "get_Schema" ? this : throw new NotSupportedException();

		public ISchema Parse(string name, string expression, Type? modelType = null)
		{
			Assert.Equal("Rows", name);
			Assert.Equal("Id", expression);
			Assert.Equal(typeof(Row), modelType);
			return null!;
		}
	}
	#endregion
}
