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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Runtime;

/// <summary>为本次运行提供可信目录、已装配的驱动和当前业务作用域的授权能力。</summary>
/// <remarks>通常按执行尝试创建。驱动和回调由宿主管理，复用时必须处于同一业务作用域，并保证所借用的能力支持相应的并发访问。</remarks>
public sealed class QueryHost
{
	#region 委托定义
	/// <summary>核实当前主体是否可以通过指定入口使用本次公开实参。</summary>
	public delegate ValueTask<bool> Authorizer(QueryCatalog.Entry entry, ImmutableArray<QueryBinder.Argument> arguments, CancellationToken cancellation);
	/// <summary>为一项已获准的宿主规则取得当前不可变值。</summary>
	public delegate ValueTask<SharedDatasetBinder.HostValue> Resolver(QueryCatalog.Entry entry, SharedDatasetBinder.HostRule rule, CancellationToken cancellation);
	#endregion

	#region 私有变量
	private readonly Dictionary<string, Driver> _drivers = new(StringComparer.Ordinal);
	private readonly Authorizer _authorize;
	private readonly Resolver? _resolve;
	#endregion

	#region 构造函数
	/// <summary>创建不需要动态宿主规则的查询宿主。</summary>
	public QueryHost(QueryCatalog catalog, IEnumerable<Driver> drivers, Authorizer authorize)
	{
		this.Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
		_authorize = authorize ?? throw new ArgumentNullException(nameof(authorize));
		ArgumentNullException.ThrowIfNull(drivers);

		if(!authorize.HasSingleTarget)
			throw new ArgumentException(Properties.Resources.Dataset_SingleTarget_Message, nameof(authorize));

		foreach(var driver in drivers)
		{
			ArgumentNullException.ThrowIfNull(driver);
			if(!_drivers.TryAdd(driver.Name, driver))
				throw new ArgumentException(Properties.Resources.Definition_Duplicate_Message, nameof(drivers));
		}
	}

	/// <summary>创建支持逐次异步准备宿主值的查询宿主。</summary>
	public QueryHost(QueryCatalog catalog, IEnumerable<Driver> drivers, Authorizer authorize, Resolver resolve) : this(catalog, drivers, authorize)
	{
		_resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
		if(!resolve.HasSingleTarget)
			throw new ArgumentException(Properties.Resources.Dataset_SingleTarget_Message, nameof(resolve));
	}
	#endregion

	#region 公共属性
	/// <summary>获取本次执行的固定查询目录。</summary>
	public QueryCatalog Catalog { get; }
	#endregion

	#region 准备与打开
	internal async ValueTask<Prepared?[]> PrepareAsync(ReportPlan plan, ParameterValues parameters, DatasetExecutor.Budget budget, CancellationToken cancellation)
	{
		var selected = new (QueryCatalog.Entry Entry, IQueryDriver Driver)[plan.Queries.Length];

		for(int i = 0; i < selected.Length; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			var approval = plan.Queries[i];

			if(!this.Catalog.TryGetEntry(approval.Id, out var entry) || entry.Dependency.Requirement.Digest != approval.Digest ||
				!_drivers.TryGetValue(entry.Source.Driver, out var driver) || driver.Version != entry.Source.DriverVersion ||
				driver.Instance.Name != driver.Name || entry.Binder is { Rules.IsEmpty: false } && _resolve == null)
				throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

			selected[i] = (entry, driver.Instance);
		}

		var prepared = new Prepared?[plan.Datasets.Length];
		long reserved = 0;

		try
		{
			for(int i = 0; i < plan.Datasets.Length; i++)
			{
				var step = plan.Datasets[i];
				if(step.Query < 0)
					continue;

				var (entry, driver) = selected[step.Query];
				var dataset = plan.Definition.Datasets[i];
				var binder = entry.Binder;
				long before = reserved;
				// 公开实参、命令实参及其索引按本地使用位置计量。固定值与描述由目录持有。
				Reserve(192L + step.Mappings.Length * 48L + (binder?.Target.Parameters.Length ?? 0) * 48L);
				var arguments = QueryBinder.Bind(plan.Definition, entry.Descriptor, step.Mappings, parameters);
				await this.AuthorizeAsync(entry, arguments, cancellation);
				var inputs = arguments;

				if(binder != null)
				{
					long temporary = binder.Rules.Length * 24L;
					Reserve(temporary);

					try
					{
						var values = new SharedDatasetBinder.HostValue[binder.Rules.Length];

						for(int j = 0; j < values.Length; j++)
						{
							cancellation.ThrowIfCancellationRequested();
							var rule = binder.Rules[j];
							var value = await _resolve!(entry, rule, cancellation);
							cancellation.ThrowIfCancellationRequested();
							SharedDatasetBinder.CheckHostValue(rule, value);
							Reserve(value.Value is string text ? 32L + 2L * text.Length : 40L);
							values[j] = value;
						}

						inputs = binder.Bind(arguments, values);
					}
					finally
					{
						budget.Release(temporary);
						reserved -= temporary;
					}
				}

				var context = new QueryContext(dataset, entry, arguments, inputs);
				cancellation.ThrowIfCancellationRequested();
				driver.Validate(context);
				cancellation.ThrowIfCancellationRequested();
				prepared[i] = new(context, driver, reserved - before);
			}

			return prepared;
		}
		catch
		{
			// 整份绑定成功后才移交给执行上下文。当前项及之前各项都由本次准备负责。
			budget.Release(reserved);
			throw;
		}

		void Reserve(long size)
		{
			if(!budget.TryReserve(size))
				throw new InsufficientMemoryException(Properties.Resources.Execution_Memory_Message);

			reserved += size;
		}
	}

	internal async ValueTask<DatasetReader> OpenAsync(Prepared prepared, DatasetReader.Limits limits, CancellationToken cancellation)
	{
		var context = prepared.Context;
		await this.AuthorizeAsync(context.Entry, context.Arguments, cancellation);
		return await prepared.Driver.OpenAsync(context, limits, cancellation);
	}

	private async ValueTask AuthorizeAsync(QueryCatalog.Entry entry, ImmutableArray<QueryBinder.Argument> arguments, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		bool allowed = await _authorize(entry, arguments, cancellation);
		cancellation.ThrowIfCancellationRequested();

		if(!allowed)
			throw new UnauthorizedAccessException(Properties.Resources.Query_AccessDenied_Message);
	}
	#endregion

	#region 嵌套类型
	/// <summary>本机已装配的驱动及其确切版本。</summary>
	public sealed class Driver
	{
		/// <summary>登记一个由业务作用域管理的驱动实例。</summary>
		public Driver(IQueryDriver instance, string version)
		{
			this.Instance = instance ?? throw new ArgumentNullException(nameof(instance));
			this.Name = DefinitionUtility.Name(instance.Name);
			this.Version = DefinitionUtility.Label(version);
		}

		/// <summary>获取驱动名称。</summary>
		public string Name { get; }
		/// <summary>获取装配版本。</summary>
		public string Version { get; }
		/// <summary>获取驱动实例。</summary>
		public IQueryDriver Instance { get; }

		public override string ToString() => $"{this.Name}@{this.Version}";
	}

	internal sealed class Prepared(QueryContext context, IQueryDriver driver, long reserved)
	{
		internal QueryContext Context { get; } = context;
		internal IQueryDriver Driver { get; } = driver;
		internal long Reserved { get; } = reserved;
	}
	#endregion
}
