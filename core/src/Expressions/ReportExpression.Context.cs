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

using System.Globalization;
using System.Collections.Immutable;
using System.Collections.Concurrent;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Expressions;

partial class ReportExpression
{
	#region 嵌套类型
	/// <summary>一次试算或呈现的只读输入。派生的行、分组与页面上下文共享命名结果。</summary>
	public sealed class Context
	{
		#region 构造函数
		/// <summary>固定参数、执行时间和本次可以读取的已封存结果。</summary>
		/// <param name="definition">编译使用的报表定义。</param>
		/// <param name="parameters">本次运行的参数。</param>
		/// <param name="executionTime">本次运行的起始时间。</param>
		/// <param name="results">名称与结构均匹配的完整结果批次。</param>
		public Context(ReportDefinition definition, ParameterValues parameters, DateTimeOffset executionTime,
			IReadOnlyDictionary<string, IReadOnlyList<RecordBatch>>? results = null)
		{
			ArgumentNullException.ThrowIfNull(definition);
			ArgumentNullException.ThrowIfNull(parameters);
			this.Definition = definition;
			this.Parameters = parameters.BindTo(definition.Parameters, nameof(parameters));
			this.ExecutionTime = executionTime;
			this.Culture = CultureInfo.GetCultureInfo(definition.Culture);
			var items = ImmutableDictionary.CreateBuilder<string, Result>(StringComparer.Ordinal);

			if(results != null)
			{
				foreach(var pair in results)
					items.Add(pair.Key, this.Snapshot(pair.Key, pair.Value));
			}

			this.Results = items.ToImmutable();
		}

		private Context(Context source)
		{
			this.Definition = source.Definition;
			this.Parameters = source.Parameters;
			this.ExecutionTime = source.ExecutionTime;
			this.Culture = source.Culture;
			this.Results = source.Results;
		}
		#endregion

		#region 内部属性
		internal ReportDefinition Definition { get; }
		internal ParameterValues Parameters { get; }
		internal DateTimeOffset ExecutionTime { get; }
		internal CultureInfo Culture { get; }
		internal int Number { get; private init; }
		internal int Total { get; private init; }
		internal string? Name { get; private init; }
		internal ImmutableArray<object?> Row { get; private init; }
		internal Result? Group { get; private init; }
		internal ImmutableDictionary<string, Result> Results { get; }
		#endregion

		#region 公共方法
		/// <summary>为已定页的页头和页尾提供从一开始的页码及总页数。</summary>
		/// <param name="number">当前页码。</param>
		/// <param name="total">总页数。</param>
		/// <returns>页面上下文。</returns>
		public Context WithPage(int number, int total)
		{
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(number, total);
			return new(this) { Number = number, Total = total };
		}

		/// <summary>定位一个结果批次中的单行。</summary>
		/// <param name="name">结果名称。</param>
		/// <param name="batch">本次读取的批次。</param>
		/// <param name="index">从零开始的行下标。</param>
		/// <returns>明细行上下文。</returns>
		public Context WithRow(string name, RecordBatch batch, int index)
		{
			this.Check(name, batch);
			ArgumentOutOfRangeException.ThrowIfNegative(index);
			ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, batch.Rows.Length);
			return new(this) { Name = name, Row = batch.Rows[index] };
		}

		/// <summary>指定一个分组，保留报表范围的完整命名结果。</summary>
		/// <param name="name">分组所属的结果名称。</param>
		/// <param name="batches">本组全部批次。</param>
		/// <returns>分组上下文。</returns>
		public Context WithGroup(string name, IReadOnlyList<RecordBatch> batches) =>
			new(this) { Name = name, Group = this.Snapshot(name, batches) };

		public override string ToString() => $"{this.Definition.Name} [{this.Results.Count}]";
		#endregion

		#region 私有方法
		private Result Snapshot(string name, IReadOnlyList<RecordBatch> batches)
		{
			ArgumentNullException.ThrowIfNull(batches);
			if(!this.Definition.TryGetResultSchema(name, out _))
				throw MissingContext();
			if(batches.Count > MAXIMUM_STEPS)
				throw Limit();

			var values = ImmutableArray.CreateBuilder<RecordBatch>(batches.Count);
			for(int i = 0; i < values.Capacity; i++)
			{
				var batch = batches[i];
				this.Check(name, batch);
				values.Add(batch);
			}

			return new(values.MoveToImmutable());
		}

		private void Check(string name, RecordBatch batch)
		{
			if(batch == null || !this.Definition.TryGetResultSchema(name, out var schema) || batch.Schema != schema)
				throw MissingContext();
		}
		#endregion
	}

	internal sealed class Result(ImmutableArray<RecordBatch> batches)
	{
		internal ImmutableArray<RecordBatch> Batches { get; } = batches;
		internal long Steps { get; } = batches.Sum(batch => 1L + batch.Rows.Length);
		internal ConcurrentDictionary<(int Operation, int Index), object?> Values { get; } = new();
	}
	#endregion
}
