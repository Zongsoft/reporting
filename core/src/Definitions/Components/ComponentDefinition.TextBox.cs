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
	/// <summary>显示文字常量或文本公式的结果。</summary>
	/// <param name="name">组件名称。</param>
	/// <param name="box">组件位置和尺寸。</param>
	/// <param name="value">文本值或公式。</param>
	/// <param name="style">可选的显示样式。</param>
	/// <param name="visible">组件的可见条件，未指定时始终可见。</param>
	public sealed class TextBox(string name, Bounds box, ReportValue<string> value, StyleSettings? style = null, ReportValue<bool>? visible = null) : ComponentDefinition(name, box, visible)
	{
		/// <summary>获取文本值或公式。</summary>
		public ReportValue<string> Value { get; } = value ?? throw new ArgumentNullException(nameof(value));
		/// <summary>获取可选的显示样式。</summary>
		public StyleSettings? Style { get; } = style;

		/// <inheritdoc/>
		public override TextBox WithBox(Bounds box) => new(this.Name, box, this.Value, this.Style, this.Visible);
	}
}
