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

using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Expressions;

namespace Zongsoft.Reporting.Runtime;

/// <summary>从冻结定义编译的只读计划。可以由多个执行同时使用。</summary>
public sealed class ReportPlan
{
	#region 私有变量
	private readonly ImmutableDictionary<(object Formula, ReportExpression.Scope Scope, string? Name), ReportExpression> _expressions;
	#endregion

	#region 构造函数
	internal ReportPlan(ReportDefinition definition, ReportCompiler.DependenciesUsed bindings, ImmutableArray<ReportCompiler.Requirement> queries,
		ImmutableArray<Dataset> datasets, ImmutableArray<Calculation> calculations, ImmutableArray<Component> components,
		ImmutableArray<(string Name, int Body, ResultSchema Schema)> results, ImmutableArray<int> producers, ImmutableArray<string> slots,
		ImmutableDictionary<(object Formula, ReportExpression.Scope Scope, string? Name), ReportExpression> expressions)
	{
		this.Definition = definition;
		this.DependencyDigest = bindings.Compute(out var dependencies, out var uses);
		this.Dependencies = dependencies;
		this.Uses = uses;
		this.Queries = queries;
		this.Datasets = datasets;
		this.Calculations = calculations;
		this.Components = components;
		this.Results = results;
		this.Producers = producers;
		this.Slots = slots;
		this.ResultNames = [.. results.Select(result => result.Name)];
		_expressions = expressions;

		var used = expressions.Values.SelectMany(expression => expression.ResultNames).ToHashSet(StringComparer.Ordinal);
		foreach(var component in components)
		{
			if(component.Result >= 0)
				used.Add(results[component.Result].Name);
		}

		this.LayoutResultNames = [.. this.ResultNames.Where(used.Contains)];
	}
	#endregion

	#region 公共属性
	/// <summary>获取编译使用的报表定义。</summary>
	public ReportDefinition Definition { get; }
	/// <summary>获取按执行顺序排列的结果名称。</summary>
	public ImmutableArray<string> ResultNames { get; }
	/// <summary>获取组件和公式直接读取的结果名，按执行顺序排列。</summary>
	public ImmutableArray<string> LayoutResultNames { get; }
	/// <summary>获取实际使用的依赖及其使用关系的摘要。每次执行仍须独立授权。</summary>
	public Checksum DependencyDigest { get; }
	#endregion

	#region 内部属性
	internal ImmutableArray<ReportCompiler.Requirement> Dependencies { get; }
	internal ImmutableArray<(string Name, ReportCompiler.Requirement Target)> Uses { get; }
	internal ImmutableArray<ReportCompiler.Requirement> Queries { get; }
	internal ImmutableArray<Dataset> Datasets { get; }
	internal ImmutableArray<Calculation> Calculations { get; }
	internal ImmutableArray<Component> Components { get; }
	internal ImmutableArray<(string Name, int Body, ResultSchema Schema)> Results { get; }
	internal ImmutableArray<int> Producers { get; }
	internal ImmutableArray<string> Slots { get; }
	#endregion

	#region 公共方法
	/// <summary>根据编译时绑定的属性求值。空布尔值按不可见处理。</summary>
	/// <typeparam name="T">属性标量类型。</typeparam>
	/// <param name="value">计划定义中的属性值。</param>
	/// <param name="context">本次试算或呈现的上下文。</param>
	/// <param name="cancellation">取消令牌。</param>
	/// <returns>字面值或公式结果。</returns>
	public T? Evaluate<T>(ReportValue<T> value, ReportExpression.Context context, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(value);
		ArgumentNullException.ThrowIfNull(context);
		cancellation.ThrowIfCancellationRequested();

		if(!ReferenceEquals(this.Definition, context.Definition))
			throw new InvalidOperationException(Properties.Resources.Expression_Context_Message);
		if(value is ReportValue<T>.Literal literal)
			return literal.Value;

		var scope = context.Number > 0 ? ReportExpression.Scope.Page : context.Name == null ? ReportExpression.Scope.Report :
			context.Group != null ? ReportExpression.Scope.Group : ReportExpression.Scope.Row;

		if(!_expressions.TryGetValue((value, scope, context.Name), out var expression) &&
			!_expressions.TryGetValue((value, ReportExpression.Scope.Report, null), out expression))
			throw new InvalidOperationException(Properties.Resources.Expression_Context_Message);

		return expression.Evaluate(context, cancellation) is T result ? result : default;
	}
	#endregion

	#region 重写方法
	public override string ToString() => $"{this.Definition.Name} [{this.Datasets.Length}, {this.Calculations.Length}]";
	#endregion

	#region 内部步骤
	internal sealed class Dataset(int slot, int query, ImmutableArray<(int Target, int Parameter)> mappings)
	{
		internal int Slot { get; } = slot;
		internal int Query { get; } = query;
		internal ImmutableArray<(int Target, int Parameter)> Mappings { get; } = mappings;
	}

	internal sealed class Calculation(ReportCompiler.Dependencies.Function? function, ImmutableArray<Input> inputs)
	{
		internal ReportCompiler.Dependencies.Function? Function { get; } = function;
		internal ImmutableArray<Input> Inputs { get; } = inputs;
	}

	internal sealed class Input(string alias, int result, ImmutableArray<int> keys, ImmutableArray<int> measures)
	{
		internal string Alias { get; } = alias;
		internal int Result { get; } = result;
		internal ImmutableArray<int> Keys { get; } = keys;
		internal ImmutableArray<int> Measures { get; } = measures;
	}

	internal sealed class Component(ComponentDefinition item, int result, ImmutableArray<int> fields, int group = -1, int resource = -1)
	{
		internal ComponentDefinition Item { get; } = item;
		internal int Result { get; } = result;
		internal ImmutableArray<int> Fields { get; } = fields;
		internal int Group { get; } = group;
		internal int Resource { get; } = resource;
	}
	#endregion
}
