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

namespace Zongsoft.Reporting.Definitions;

partial class ComponentDefinition
{
	/// <summary>按声明的列顺序展示结果，允许多列使用同一字段。</summary>
	/// <param name="name">组件名称。</param>
	/// <param name="box">组件位置和尺寸。</param>
	/// <param name="resultName">绑定的结果名称。</param>
	/// <param name="columns">有序的非空列集合。</param>
	/// <param name="repeatHeader">是否在续页重复表头。</param>
	/// <param name="groupBy">分组字段名称。</param>
	/// <param name="style">可选的显示样式。</param>
	/// <param name="visible">组件的可见条件，未指定时始终可见。</param>
	public sealed class Table(string name, Bounds box, string resultName, IEnumerable<Table.Column> columns, bool repeatHeader,
		string? groupBy = null, StyleSettings? style = null, ReportValue<bool>? visible = null) : ComponentDefinition(name, box, visible)
	{
		#region 公共属性
		/// <summary>获取绑定的结果名称。</summary>
		public string ResultName { get; } = DefinitionUtility.Name(resultName);
		/// <summary>获取有序的非空列集合。</summary>
		public ImmutableArray<Column> Columns { get; } = DefinitionUtility.Snapshot(columns);
		/// <summary>获取是否在续页重复表头。</summary>
		public bool RepeatHeader { get; } = repeatHeader;
		/// <summary>获取分组字段名称。</summary>
		public string? GroupBy { get; } = groupBy == null ? null : DefinitionUtility.Name(groupBy);
		/// <summary>获取可选的显示样式。</summary>
		public StyleSettings? Style { get; } = style;
		#endregion

		#region 公共方法
		/// <inheritdoc/>
		public override Table WithBox(Bounds box) =>
			new(this.Name, box, this.ResultName, this.Columns, this.RepeatHeader, this.GroupBy, this.Style, this.Visible);

		/// <summary>替换表格的全部列，保留数据绑定、分组、重复表头和样式。</summary>
		/// <param name="columns">按显示顺序排列的非空列序列。</param>
		/// <returns>包含新列的表格。</returns>
		public Table WithColumns(IEnumerable<Column> columns) =>
			new(this.Name, this.Box, this.ResultName, columns, this.RepeatHeader, this.GroupBy, this.Style, this.Visible);
		#endregion

		#region 嵌套类型
		/// <summary>声明表格中的一列。</summary>
		/// <param name="field">字段名称。</param>
		/// <param name="label">列标题。</param>
		/// <param name="width">以微米计量的列宽。</param>
		/// <param name="total">合计方式。</param>
		/// <param name="style">可选的显示样式。</param>
		public sealed class Column(string field, string label, int width, AggregateFunction? total = null, StyleSettings? style = null)
		{
			#region 公共属性
			/// <summary>获取字段名称。</summary>
			public string Field { get; } = DefinitionUtility.Name(field);
			/// <summary>获取列标题。</summary>
			public string Label { get; } = DefinitionUtility.Label(label);
			/// <summary>获取以微米计量的列宽。</summary>
			public int Width { get; } = DefinitionUtility.Positive(width);
			/// <summary>获取合计方式。</summary>
			public AggregateFunction? Total { get; } = total == null ? null : DefinitionUtility.Defined(total.Value, nameof(total));
			/// <summary>获取可选的显示样式。</summary>
			public StyleSettings? Style { get; } = style;
			#endregion

			#region 公共方法
			/// <summary>替换列标题，保留字段、列宽、合计方式和样式。</summary>
			/// <param name="label">新的列标题。</param>
			/// <returns>使用新标题的列。</returns>
			public Column WithLabel(string label) => new(this.Field, label, this.Width, this.Total, this.Style);
			#endregion

			#region 重写方法
			public override string ToString() => $"{this.Field} ({this.Width})";
			#endregion
		}
		#endregion
	}
}
