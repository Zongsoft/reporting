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

using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

using Zongsoft.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data.Drivers;

partial class ServiceQueryDriver
{
	/// <summary>本次已批准的命名命令及其服务调用。条件工厂仅按有序实参创建新的非空限制，不执行查询。</summary>
	public abstract class Binding
	{
		#region 私有变量
		private readonly Func<ImmutableArray<QueryBinder.Argument>, ICondition?> _criteria;
		#endregion

		#region 构造函数
		private Binding(QueryCatalog.Entry entry, IDataService service, Func<ImmutableArray<QueryBinder.Argument>, ICondition?> criteria, bool deferred)
		{
			ArgumentNullException.ThrowIfNull(entry);
			if(entry.Source.Driver != "DataService" || entry.Request is not QueryRequest.Command { ResultIndex: 0 })
				throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(entry));

			this.Entry = entry;
			this.Service = service ?? throw new ArgumentNullException(nameof(service));
			this.Deferred = deferred;
			_criteria = Check(criteria);
		}
		#endregion

		#region 绑定工厂
		/// <summary>按已批准的实体模式及排序读取完整明细，投影应核实已选择的字段及赋值状态。</summary>
		public static Binding Select<TModel>(QueryCatalog.Entry entry, IDataService<TModel> service,
			Func<ImmutableArray<QueryBinder.Argument>, ICondition?> criteria, string schema, IEnumerable<Sorting> sortings,
			Func<TModel, ImmutableArray<object?>> project)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(schema);
			var order = GetOrder(sortings);
			return new Rows<TModel>(entry, service, criteria, project,
				condition => service.SelectAsync(condition, schema, Paging.Disabled, new DataSelectOptions(), [.. order], CancellationToken.None));
		}

		/// <summary>按固定键、聚合、别名与排序读取分组结果，每次调用单独构造分组设置。</summary>
		public static Binding Group<TResult>(QueryCatalog.Entry entry, IDataService service,
			Func<ImmutableArray<QueryBinder.Argument>, ICondition?> criteria, Func<Grouping> grouping, IEnumerable<Sorting> sortings,
			Func<TResult, ImmutableArray<object?>> project)
		{
			var template = Check(grouping)();
			if(template == null || template.Filter != null || template.Keys.Length == 0 || template.Aggregates.IsEmpty)
				throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(grouping));

			var keys = template.Keys.Select(key => key.Alias == null ? key.Name : $"{key.Name}:{key.Alias}").ToArray();
			var aggregates = template.Aggregates.ToArray();
			var order = GetOrder(sortings);

			return new Rows<TResult>(entry, service, criteria, project, condition =>
				service.SelectAsync<TResult>(CreateGrouping(keys, aggregates), condition, null, Paging.Disabled,
					new DataSelectOptions(), [.. order], CancellationToken.None));
		}

		/// <summary>执行一次标量聚合，始终交付一行。结果为空时仍须符合目标列的可空性。</summary>
		public static Binding Aggregate<TValue>(QueryCatalog.Entry entry, IDataService service,
			Func<ImmutableArray<QueryBinder.Argument>, ICondition?> criteria, DataAggregate aggregate)
			where TValue : struct, IEquatable<TValue> => new Scalar<TValue>(entry, service, criteria, aggregate);
		#endregion

		#region 内部成员
		internal QueryCatalog.Entry Entry { get; }
		internal IDataService Service { get; }
		internal bool Deferred { get; }

		internal abstract DatasetReader Open(QueryContext context, DatasetReader.Limits limits, Action verify);

		internal ICondition GetCriteria(QueryContext context)
		{
			var criteria = _criteria(context.GetInputs(this.Entry));
			return criteria != null && HasScope(criteria) ? criteria : throw new UnauthorizedAccessException(Properties.Resources.Query_AccessDenied_Message);
		}
		#endregion

		#region 私有方法
		private static bool HasScope(ICondition condition) => condition switch
		{
			ConditionCollection conditions => conditions.Count > 0 && conditions.All(HasScope),
			Condition { Operator: ConditionOperator.In or ConditionOperator.NotIn } item => item.Value is ICollection { Count: > 0 },
			Condition item => item.Value is ICondition child ? HasScope(child) : item.Value != null,
			_ => false,
		};

		private static T Check<T>(T callback, [CallerArgumentExpression(nameof(callback))] string? name = null) where T : Delegate
		{
			ArgumentNullException.ThrowIfNull(callback, name);
			return callback.HasSingleTarget ? callback : throw new ArgumentException(Properties.Resources.Dataset_SingleTarget_Message, name);
		}

		private static ImmutableArray<Sorting> GetOrder(IEnumerable<Sorting> sortings)
		{
			ArgumentNullException.ThrowIfNull(sortings);
			var items = sortings.ToImmutableArray();
			if(items.Any(item => string.IsNullOrWhiteSpace(item.Name) || !Enum.IsDefined(item.Mode)))
				throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(sortings));

			return items;
		}

		private static Grouping CreateGrouping(string[] keys, DataAggregate[] aggregates)
		{
			var grouping = Grouping.Group(keys);

			foreach(var item in aggregates)
			{
				grouping = item.Function switch
				{
					DataAggregateFunction.Count => grouping.Count(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.Sum => grouping.Sum(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.Average => grouping.Average(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.Minimum => grouping.Minimum(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.Maximum => grouping.Maximum(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.Median => grouping.Median(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.Deviation => grouping.Deviation(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.DeviationPopulation => grouping.DeviationPopulation(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.Variance => grouping.Variance(item.Name, item.Distinct, item.Alias),
					DataAggregateFunction.VariancePopulation => grouping.VariancePopulation(item.Name, item.Distinct, item.Alias),
					_ => throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message),
				};
			}

			return grouping;
		}
		#endregion

		#region 行序列
		private sealed class Rows<T>(QueryCatalog.Entry entry, IDataService service, Func<ImmutableArray<QueryBinder.Argument>, ICondition?> criteria,
			Func<T, ImmutableArray<object?>> project, Func<ICondition, IAsyncEnumerable<T>> select) : Binding(entry, service, criteria, true)
		{
			private readonly Func<T, ImmutableArray<object?>> _project = Check(project);

			internal override DatasetReader Open(QueryContext context, DatasetReader.Limits limits, Action verify) =>
				DatasetReader.FromAsyncRows(context.Schema, limits, token => this.ReadAsync(context, verify, token), _project);

			private async IAsyncEnumerable<T> ReadAsync(QueryContext context, Action verify, [EnumeratorCancellation] CancellationToken cancellation)
			{
				cancellation.ThrowIfCancellationRequested();
				verify();
				var condition = this.GetCriteria(context);
				cancellation.ThrowIfCancellationRequested();

				// SelectAsync 会立即启动服务准备。内层等待直至推进退出，避免取消后提前释放仍在使用的身份和服务。
				var iterator = select(condition).GetAsyncEnumerator(CancellationToken.None);
				Exception? failure = null;

				try
				{
					while(true)
					{
						T item;

						try
						{
							bool more = await iterator.MoveNextAsync();
							cancellation.ThrowIfCancellationRequested();
							verify();

							if(!more)
								yield break;

							item = iterator.Current;
						}
						catch(Exception error)
						{
							failure = error;
							throw;
						}

						yield return item;
						cancellation.ThrowIfCancellationRequested();
						verify();
					}
				}
				finally
				{
					await DatasetExecutor.DisposeAsync(iterator, failure);
				}
			}
		}
		#endregion

		#region 标量结果
		private sealed class Scalar<T> : Binding where T : struct, IEquatable<T>
		{
			private readonly DataAggregate _aggregate;

			internal Scalar(QueryCatalog.Entry entry, IDataService service, Func<ImmutableArray<QueryBinder.Argument>, ICondition?> criteria,
				DataAggregate aggregate) : base(entry, service, criteria, false)
			{
				var fields = entry.Descriptor.Schema.Fields;
				if(fields.Length != 1 || !ScalarValue.Matches(fields[0].Type, default(T)) ||
					aggregate.Function == DataAggregateFunction.Count && typeof(T) != typeof(long))
					throw new ArgumentException(Properties.Resources.Query_SchemaMismatch_Message, nameof(entry));

				if(!Enum.IsDefined(aggregate.Function) || string.IsNullOrWhiteSpace(aggregate.Name))
					throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(aggregate));

				_aggregate = aggregate;
			}

			internal override DatasetReader Open(QueryContext context, DatasetReader.Limits limits, Action verify) =>
				DatasetReader.FromAsyncRows(context.Schema, limits, token => this.ReadAsync(context, verify, token), row => row, () => new(1));

			private async IAsyncEnumerable<ImmutableArray<object?>> ReadAsync(QueryContext context, Action verify,
				[EnumeratorCancellation] CancellationToken cancellation)
			{
				cancellation.ThrowIfCancellationRequested();
				verify();
				var condition = this.GetCriteria(context);
				cancellation.ThrowIfCancellationRequested();
				var value = await this.Service.AggregateAsync<T>(_aggregate, condition, new DataAggregateOptions(), cancellation);
				cancellation.ThrowIfCancellationRequested();
				verify();

				if(value == null && _aggregate.Function == DataAggregateFunction.Count)
					throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);

				yield return [value];
			}
		}
		#endregion
	}
}
