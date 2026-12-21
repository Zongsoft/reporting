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
	/// <summary>显示一条分隔线。</summary>
	/// <param name="name">组件名称。</param>
	/// <param name="box">组件位置和尺寸。</param>
	/// <param name="color">线条颜色。</param>
	/// <param name="visible">组件的可见条件，未指定时始终可见。</param>
	public sealed class Line(string name, Bounds box, string color, ReportValue<bool>? visible = null) : ComponentDefinition(name, box, visible)
	{
		/// <summary>获取线条颜色。</summary>
		public string Color { get; } = DefinitionUtility.Color(color);

		/// <inheritdoc/>
		public override Line WithBox(Bounds box) => new(this.Name, box, this.Color, this.Visible);
	}
}
