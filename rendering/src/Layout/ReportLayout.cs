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

using System.Runtime.CompilerServices;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Expressions;

namespace Zongsoft.Reporting.Rendering.Layout;

/// <summary>使用本次运行的固定计划、参数和执行时刻，将已授权的命名结果排成物理页。</summary>
public sealed partial class ReportLayout
{
	#region 私有变量
	private readonly ReportPlan _plan;
	private readonly ParameterValues _parameters;
	private readonly DateTimeOffset _executionTime;
	private readonly Limits _limits;
	#endregion

	#region 构造函数
	/// <summary>绑定与快照对应的排版材料，每次分页独立计量。</summary>
	/// <param name="plan">生成结果时使用的编译计划。</param>
	/// <param name="parameters">运行时的参数值。</param>
	/// <param name="executionTime">运行时的执行时刻。</param>
	/// <param name="limits">本次排版使用的资源上限。</param>
	public ReportLayout(ReportPlan plan, ParameterValues parameters, DateTimeOffset executionTime, Limits? limits = null)
	{
		_plan = plan ?? throw new ArgumentNullException(nameof(plan));
		_parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
		_executionTime = executionTime;
		_limits = limits ?? new Limits();
		ArgumentOutOfRangeException.ThrowIfNegative(_limits.MaxRows);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_limits.MaxPages);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_limits.MaxElements);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_limits.MaxWorkingBytes);
	}
	#endregion

	#region 分页方法
	/// <summary>读取计划引用的封存结果，先完成断页，再求出每页的页头、页尾及页码。</summary>
	/// <param name="input">本次渲染获准使用的输入。</param>
	/// <param name="cancellation">取消信号。</param>
	/// <returns>按节和页码排列的物理页。</returns>
	public async IAsyncEnumerable<ReportPage> PaginateAsync(RenderInput input, [EnumeratorCancellation] CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(input);
		cancellation.ThrowIfCancellationRequested();

		var budget = new Budget(_limits);
		var results = await this.ReadAsync(input, budget, cancellation);
		var context = new ReportExpression.Context(_plan.Definition, _parameters, _executionTime, results);
		var session = new Session(_plan, results, context, budget, cancellation);

		foreach(var page in session.Paginate())
		{
			cancellation.ThrowIfCancellationRequested();
			yield return page;
		}

		cancellation.ThrowIfCancellationRequested();
	}
	#endregion

	#region 输入核对
	private async ValueTask<Dictionary<string, IReadOnlyList<RecordBatch>>> ReadAsync(RenderInput input, Budget budget, CancellationToken cancellation)
	{
		long remaining = _limits.MaxRows;
		var results = new Dictionary<string, IReadOnlyList<RecordBatch>>(StringComparer.Ordinal);

		// 所有结构和行数先通过检查，再枚举第一份结果。未参与页面的输入不回读。
		foreach(var name in _plan.LayoutResultNames)
		{
			cancellation.ThrowIfCancellationRequested();

			if(!input.Snapshot.TryGetResult(name, out var result) ||
				!_plan.Definition.TryGetResultSchema(name, out var schema) || schema != result.Schema)
				throw InvalidResult(name);

			if(result.RowCount > remaining)
				throw Limit();

			remaining -= result.RowCount;
			budget.Reserve(256L + schema.Fields.Length * 64L);
		}

		foreach(var name in _plan.LayoutResultNames)
		{
			cancellation.ThrowIfCancellationRequested();
			if(!input.Snapshot.TryGetResult(name, out var result))
				throw InvalidResult(name);

			long rows = result.RowCount;
			var batches = new List<RecordBatch>();

			await foreach(var batch in input.ReadResultAsync(name, cancellation).WithCancellation(cancellation))
			{
				cancellation.ThrowIfCancellationRequested();

				if(batch == null || batch.Schema != result.Schema || batch.Rows.Length > rows ||
					batch.Rows.IsEmpty && (result.RowCount != 0 || batches.Count != 0))
					throw InvalidResult(name);

				budget.Reserve(192);
				foreach(var row in batch.Rows)
				{
					cancellation.ThrowIfCancellationRequested();
					budget.Reserve(96L + row.Length * 48L);

					foreach(var value in row)
					{
						if(value is string text)
							budget.Reserve(text.Length * 2L);
					}
				}

				rows -= batch.Rows.Length;
				// 只保留清单的结构实例，避免重复保存每个批次的字段索引。
				batches.Add(ReferenceEquals(result.Schema, batch.Schema) ? batch : new RecordBatch(result.Schema, batch.Rows));
			}

			if(rows != 0)
				throw InvalidResult(name);

			// 文件快照的零行结果可以没有分片，仍按清单保留字段结构。
			if(batches.Count == 0)
			{
				budget.Reserve(192);
				batches.Add(new RecordBatch(result.Schema, []));
			}

			results.Add(name, batches.ToArray());
		}

		return results;
	}

	private static InvalidDataException InvalidResult(string name) => new(string.Format(Properties.Resources.Layout_Result_Message, name));
	private static InvalidOperationException Limit() => new(Properties.Resources.Layout_Limit_Message);
	private static InvalidOperationException Overflow(string name) => new(string.Format(Properties.Resources.Layout_Overflow_Message, name));
	private static NotSupportedException Unsupported(string name) => new(string.Format(Properties.Resources.Layout_Unsupported_Message, name));
	#endregion

	#region 嵌套类型
	/// <summary>单次分页允许保留的输入和版面规模。</summary>
	public sealed class Limits
	{
		/// <summary>获取所有参与布局的命名结果累计允许的行数。</summary>
		public long MaxRows { get; init; } = 100_000;
		/// <summary>获取允许的物理页数。</summary>
		public int MaxPages { get; init; } = 4096;
		/// <summary>获取允许的物理片段总数，含重印的表头。</summary>
		public int MaxElements { get; init; } = 250_000;
		/// <summary>获取输入批次和物理片段的保留开销估算上限。</summary>
		public long MaxWorkingBytes { get; init; } = 64L * 1024 * 1024;
	}

	private sealed class Budget(Limits limits)
	{
		private int _pages = limits.MaxPages;
		private int _elements = limits.MaxElements;
		private long _bytes = limits.MaxWorkingBytes;

		internal void Page()
		{
			if(_pages-- == 0)
				throw Limit();

			this.Reserve(512);
		}

		internal void Element(string value)
		{
			if(_elements-- == 0)
				throw Limit();

			this.Reserve(320L + value.Length * 2L);
		}

		internal void Reserve(long size)
		{
			if(size > _bytes)
				throw Limit();

			_bytes -= size;
		}
	}
	#endregion
}
