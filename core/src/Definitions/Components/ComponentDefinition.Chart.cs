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

namespace Zongsoft.Reporting.Definitions;

partial class ComponentDefinition
{
	/// <summary>表示图表的显示类型。</summary>
	public enum ChartKind
	{
		/// <summary>柱形图。</summary>
		Column,
		/// <summary>条形图。</summary>
		Bar,
		/// <summary>折线图。</summary>
		Line,
	}

	/// <summary>按分类汇总一个度量并绘制图表。</summary>
	/// <param name="name">组件名称。</param>
	/// <param name="box">组件位置和尺寸。</param>
	/// <param name="resultName">绑定的结果名称。</param>
	/// <param name="kind">图表类型。</param>
	/// <param name="category">分类字段名称。</param>
	/// <param name="measure">度量字段名称。</param>
	/// <param name="aggregate">汇总方式。</param>
	/// <param name="style">可选的显示样式。</param>
	/// <param name="visible">组件的可见条件，未指定时始终可见。</param>
	public sealed class Chart(string name, Bounds box, string resultName, ChartKind kind, string category, string measure,
		AggregateFunction aggregate, StyleSettings? style = null, ReportValue<bool>? visible = null) : ComponentDefinition(name, box, visible)
	{
		/// <summary>获取绑定的结果名称。</summary>
		public string ResultName { get; } = DefinitionUtility.Name(resultName);
		/// <summary>获取图表类型。</summary>
		public ChartKind Kind { get; } = DefinitionUtility.Defined(kind);
		/// <summary>获取分类字段名称。</summary>
		public string Category { get; } = DefinitionUtility.Name(category);
		/// <summary>获取度量字段名称。</summary>
		public string Measure { get; } = DefinitionUtility.Name(measure);
		/// <summary>获取汇总方式。</summary>
		public AggregateFunction Aggregate { get; } = DefinitionUtility.Defined(aggregate);
		/// <summary>获取可选的显示样式。</summary>
		public StyleSettings? Style { get; } = style;

		/// <inheritdoc/>
		public override Chart WithBox(Bounds box) =>
			new(this.Name, box, this.ResultName, this.Kind, this.Category, this.Measure, this.Aggregate, this.Style, this.Visible);
	}
}
