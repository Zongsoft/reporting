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
	/// <summary>显示报表声明的图片资源。</summary>
	/// <param name="name">组件名称。</param>
	/// <param name="box">组件位置和尺寸。</param>
	/// <param name="resourceName">本地资源名称。</param>
	/// <param name="alternativeText">替代文本。</param>
	/// <param name="visible">组件的可见条件，未指定时始终可见。</param>
	public sealed class Image(string name, Bounds box, string resourceName, string alternativeText, ReportValue<bool>? visible = null) : ComponentDefinition(name, box, visible)
	{
		/// <summary>获取本地资源名称。</summary>
		public string ResourceName { get; } = DefinitionUtility.Name(resourceName);
		/// <summary>获取替代文本。</summary>
		public string AlternativeText { get; } = DefinitionUtility.Label(alternativeText);

		/// <inheritdoc/>
		public override Image WithBox(Bounds box) => new(this.Name, box, this.ResourceName, this.AlternativeText, this.Visible);
	}
}
