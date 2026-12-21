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
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Expressions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Runtime;

partial class ReportCompiler
{
	#region 公共属性
	/// <summary>获取计划与发布清单使用的引擎语义版本。</summary>
	public static string EngineVersion => "reporting-0.2-fx-v1";
	#endregion

	#region 编译入口
	/// <summary>在内存中核对定义及其固定依赖，不访问任何业务来源。</summary>
	/// <param name="definition">已经冻结的报表定义。</param>
	/// <param name="dependencies">受信宿主提供的依赖，省略时使用空清单。</param>
	/// <param name="cancellation">取消令牌。</param>
	/// <returns>完整诊断和成功时生成的计划。</returns>
	public static Result Compile(ReportDefinition definition, Dependencies? dependencies = null, CancellationToken cancellation = default) =>
		Compile(definition, dependencies ?? Dependencies.Empty, false, cancellation);

	// 仅供一次性嵌入入口使用。旧宿主自行负责私有查询和自定义计算，不能据此获得可发布的计划。
	internal static ReportPlan Embed(ReportDefinition definition, ReportExecutor.Input input, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(input);
		var host = input.Host;
		var dependencies = new Dependencies(host?.Catalog.Resolve(definition, cancellation), [Dependencies.Function.Compare]);
		var result = Compile(definition, dependencies, host == null, cancellation);
		return result.Plan ?? throw new ReportDefinitionException(result.Diagnostics);
	}

	private static Result Compile(ReportDefinition definition, Dependencies dependencies, bool embedded, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(definition);
		cancellation.ThrowIfCancellationRequested();
		var validation = ReportDefinitionValidator.Validate(definition);
		cancellation.ThrowIfCancellationRequested();

		if(ReportDiagnostic.HasErrors(validation))
			return new(null, validation);

		var context = new Context(definition, dependencies, embedded, cancellation);
		context.Diagnostics.AddRange(validation);
		context.BindDatasets();
		context.BindCalculations();
		context.BindComponents();
		var diagnostics = context.Diagnostics.ToImmutable();
		var plan = ReportDiagnostic.HasErrors(diagnostics) ? null : context.Build();
		cancellation.ThrowIfCancellationRequested();
		return new(plan, diagnostics);
	}
	#endregion

	#region 编译结果
	/// <summary>一次编译的结果。存在错误时不交付部分计划。</summary>
	public sealed class Result
	{
		internal Result(ReportPlan? plan, ImmutableArray<ReportDiagnostic> diagnostics)
		{
			this.Plan = plan;
			this.Diagnostics = diagnostics;
		}

		/// <summary>获取是否已生成完整计划。</summary>
		[MemberNotNullWhen(true, nameof(Plan))]
		public bool Succeeded => this.Plan != null;
		/// <summary>获取成功时的计划。</summary>
		public ReportPlan? Plan { get; }
		/// <summary>获取按检查顺序排列的诊断。</summary>
		public ImmutableArray<ReportDiagnostic> Diagnostics { get; }
		public override string ToString() => this.Plan?.ToString() ?? $"Diagnostics[{this.Diagnostics.Length}]";
	}
	#endregion

	#region 编译上下文
	private sealed class Context(ReportDefinition definition, Dependencies dependencies, bool embedded, CancellationToken cancellation)
	{
		#region 临时索引
		private readonly DependenciesUsed _used = new();
		private readonly List<Requirement> _queries = [];
		private readonly List<ReportPlan.Dataset> _datasets = [];
		private readonly List<ReportPlan.Calculation> _calculations = [];
		private readonly List<ReportPlan.Component> _components = [];
		private readonly Dictionary<(object Formula, ReportExpression.Scope Scope, string? Name), ReportExpression> _expressions = [];
		private readonly List<(string Name, int Body, ResultSchema Schema)> _results = [];
		private readonly List<int> _producers = [];
		private readonly List<string> _slots = [];
		internal ImmutableArray<ReportDiagnostic>.Builder Diagnostics { get; } = ImmutableArray.CreateBuilder<ReportDiagnostic>();
		#endregion

		#region 数据绑定
		internal void BindDatasets()
		{
			var slots = new Dictionary<string, int>(StringComparer.Ordinal);
			var approvals = new Dictionary<string, int>(StringComparer.Ordinal);

			for(int i = 0; i < definition.Datasets.Count; i++)
			{
				cancellation.ThrowIfCancellationRequested();
				var dataset = definition.Datasets[i];
				int body = _producers.Count;
				int slot = -1, query = -1;
				ImmutableArray<(int Target, int Parameter)> mappings = [];

				if(dataset.Binding is DatasetBinding.Supplied supplied)
				{
					if(slots.TryGetValue(supplied.Slot, out var first))
					{
						slot = _datasets[first].Slot;
						body = _results[first].Body;

						if(dataset.Schema != _results[first].Schema)
							this.Diagnostics.Add(ReportDiagnostic.Factory.Contract($"Datasets[{i}].Schema", $"Datasets[{first}].Schema"));
					}
					else
					{
						slot = _slots.Count;
						slots.Add(supplied.Slot, i);
						_slots.Add(supplied.Slot);
					}
				}
				else if(!embedded && dependencies.Resolve(definition, i, this.Diagnostics) is { } entry)
				{
					var requirement = entry.Requirement;
					if(!approvals.TryGetValue(requirement.Id, out query))
					{
						query = _queries.Count;
						_queries.Add(requirement);
						approvals.Add(requirement.Id, query);
					}

					_used.Add(dataset.Name, requirement);
					mappings = QueryBinder.Compile(definition, i, entry.Descriptor, this.Diagnostics);
				}

				_datasets.Add(new(slot, query, mappings));
				if(body == _producers.Count)
					_producers.Add(i);

				_results.Add((dataset.Name, body, dataset.Schema));
			}
		}

		internal void BindCalculations()
		{
			for(int i = 0; i < definition.Calculations.Count; i++)
			{
				cancellation.ThrowIfCancellationRequested();
				var calculation = definition.Calculations[i];

				if(embedded && !calculation.Function.Reference.StartsWith("builtin/", StringComparison.Ordinal))
				{
					_calculations.Add(new(null, [.. calculation.Inputs.Select(item =>
						new ReportPlan.Input(item.Alias, this.Position(item.ResultName), [], []))]));
				}
				else if(dependencies.Resolve(calculation, i, this.Diagnostics) is { } function)
				{
					_used.Add(calculation.Name, function.Requirement);
					_calculations.Add(new(function, BindCalculation(definition, i, function, this.Diagnostics)));
				}

				_results.Add((calculation.Name, _producers.Count, calculation.Schema));
				_producers.Add(_results.Count - 1);
			}
		}

		private int Position(string name)
		{
			int index = definition.Datasets.IndexOf(name);
			if(index >= 0)
				return index;

			index = definition.Calculations.IndexOf(name);
			return index < 0 ? -1 : definition.Datasets.Count + index;
		}
		#endregion

		#region 版面绑定
		internal void BindComponents()
		{
			this.BindBand(definition.ReportHeader, "ReportHeader");

			for(int i = 0; i < definition.Sections.Count; i++)
			{
				var section = definition.Sections[i];
				this.BindBand(section.PageHeader, $"Sections[{i}].PageHeader", ReportExpression.Scope.Page);
				this.BindBand(section.Body, $"Sections[{i}].Body");
				this.BindBand(section.PageFooter, $"Sections[{i}].PageFooter", ReportExpression.Scope.Page);
			}

			this.BindBand(definition.ReportFooter, "ReportFooter");

			for(int i = 0; i < definition.Extensions.Length; i++)
			{
				if(definition.Extensions[i].Required)
					this.Diagnostics.Add(ReportDiagnostic.Factory.Missing($"Extensions[{i}].Name"));
			}
		}

		private readonly HashSet<int> _resources = [];

		private void BindBand(ReportDefinition.Band? band, string path, ReportExpression.Scope scope = ReportExpression.Scope.Report)
		{
			if(band == null)
				return;

			for(int i = 0; i < band.Items.Count; i++)
			{
				cancellation.ThrowIfCancellationRequested();
				var item = band.Items[i];
				this.BindProperties(item, $"{path}.Items[{i}]", scope);
				int result;

				switch(item)
				{
					case ComponentDefinition.Table table:
						result = this.Position(table.ResultName);
						var schema = _results[result].Schema;
						_components.Add(new(item, result, [.. table.Columns.Select(column => schema.IndexOf(column.Field))],
							table.GroupBy == null ? -1 : schema.IndexOf(table.GroupBy)));
						break;
					case ComponentDefinition.Chart chart:
						result = this.Position(chart.ResultName);
						_components.Add(new(item, result, [_results[result].Schema.IndexOf(chart.Category), _results[result].Schema.IndexOf(chart.Measure)]));
						break;
					case ComponentDefinition.Card card:
						result = this.Position(card.ResultName);
						_components.Add(new(item, result, [_results[result].Schema.IndexOf(card.Field)]));
						break;
					case ComponentDefinition.Image image:
						int index = definition.Resources.IndexOf(image.ResourceName);
						if(_resources.Add(index) && dependencies.Resolve(definition.Resources[index], index, this.Diagnostics) is { } resource &&
							!_used.Add(resource.Name, resource.Requirement))
							this.Diagnostics.Add(ReportDiagnostic.Factory.Contract($"Resources[{index}].Asset"));

						_components.Add(new(item, -1, [], resource: index));
						break;
				}
			}
		}

		private void BindProperties(ComponentDefinition item, string path, ReportExpression.Scope scope)
		{
			this.BindExpression(item.Visible, FieldType.Boolean, path + ".Visible", scope);

			if(item is ComponentDefinition.TextBox text)
				this.BindExpression(text.Value, FieldType.String, path + ".Value", scope);

			var style = item switch
			{
				ComponentDefinition.TextBox box => box.Style,
				ComponentDefinition.Table table => table.Style,
				ComponentDefinition.Chart chart => chart.Style,
				ComponentDefinition.Card card => card.Style,
				_ => null,
			};

			this.BindExpression(style?.Format, FieldType.String, path + ".Style.Format", scope);

			if(item is ComponentDefinition.Table grid)
			{
				for(int i = 0; i < grid.Columns.Length; i++)
					this.BindExpression(grid.Columns[i].Style?.Format, FieldType.String, $"{path}.Columns[{i}].Style.Format", ReportExpression.Scope.Row, grid.ResultName);
			}
		}

		private void BindExpression<T>(ReportValue<T>? value, FieldType type, string path, ReportExpression.Scope scope, string? resultName = null)
		{
			if(value is not ReportValue<T>.Formula formula || _expressions.ContainsKey((value, scope, resultName)))
				return;

			if(ReportExpression.TryCompile(definition, formula.Language, formula.Text, type, scope, resultName, path, out var expression, out var diagnostic))
				_expressions.Add((value, scope, resultName), expression);
			else
				this.Diagnostics.Add(diagnostic);
		}
		#endregion

		internal ReportPlan Build() => new(definition, _used, [.. _queries], [.. _datasets], [.. _calculations],
			[.. _components], [.. _results], [.. _producers], [.. _slots], _expressions.ToImmutableDictionary());
	}
	#endregion
}
