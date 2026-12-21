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
	/// <summary>显示单项汇总指标。</summary>
	/// <param name="name">组件名称。</param>
	/// <param name="box">组件位置和尺寸。</param>
	/// <param name="resultName">绑定的结果名称。</param>
	/// <param name="field">字段名称。</param>
	/// <param name="aggregate">汇总方式。</param>
	/// <param name="label">显示标签。</param>
	/// <param name="style">可选的显示样式。</param>
	/// <param name="visible">组件的可见条件，未指定时始终可见。</param>
	public sealed class Card(string name, Bounds box, string resultName, string field, AggregateFunction aggregate, string label,
		StyleSettings? style = null, ReportValue<bool>? visible = null) : ComponentDefinition(name, box, visible)
	{
		/// <summary>获取绑定的结果名称。</summary>
		public string ResultName { get; } = DefinitionUtility.Name(resultName);
		/// <summary>获取字段名称。</summary>
		public string Field { get; } = DefinitionUtility.Name(field);
		/// <summary>获取汇总方式。</summary>
		public AggregateFunction Aggregate { get; } = DefinitionUtility.Defined(aggregate);
		/// <summary>获取显示标签。</summary>
		public string Label { get; } = DefinitionUtility.Label(label);
		/// <summary>获取可选的显示样式。</summary>
		public StyleSettings? Style { get; } = style;

		/// <inheritdoc/>
		public override Card WithBox(Bounds box) => new(this.Name, box, this.ResultName, this.Field, this.Aggregate, this.Label, this.Style, this.Visible);
	}
}
