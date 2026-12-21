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
	/// <summary>表示文本的水平对齐方式。</summary>
	public enum Alignment
	{
		/// <summary>左对齐。</summary>
		Left,
		/// <summary>居中。</summary>
		Center,
		/// <summary>右对齐。</summary>
		Right,
	}

	/// <summary>表示可共享的样式，未指定的属性继承上级设置。</summary>
	/// <param name="font">字体名称。</param>
	/// <param name="fontSize">以微米计量的字号。</param>
	/// <param name="color">文字颜色。</param>
	/// <param name="background">背景颜色。</param>
	/// <param name="alignment">水平对齐方式。</param>
	/// <param name="format">显示格式的字面值或公式。</param>
	public sealed class StyleSettings(string? font = null, int? fontSize = null, string? color = null, string? background = null,
		Alignment? alignment = null, ReportValue<string>? format = null)
	{
		/// <summary>获取字体名称。</summary>
		public string? Font { get; } = font == null ? null : DefinitionUtility.Label(font);
		/// <summary>获取以微米计量的字号。</summary>
		public int? FontSize { get; } = fontSize == null ? null : DefinitionUtility.Positive(fontSize.Value, nameof(fontSize));
		/// <summary>获取文字颜色。</summary>
		public string? Color { get; } = color == null ? null : DefinitionUtility.Color(color);
		/// <summary>获取背景颜色。</summary>
		public string? Background { get; } = background == null ? null : DefinitionUtility.Color(background);
		/// <summary>获取水平对齐方式。</summary>
		public Alignment? Alignment { get; } = alignment == null ? null : DefinitionUtility.Defined(alignment.Value, nameof(alignment));
		/// <summary>获取显示格式的字面值或公式，未指定时继承上级设置。</summary>
		public ReportValue<string>? Format { get; } = format is ReportValue<string>.Literal literal && !DefinitionUtility.IsLabel(literal.Value) ?
			throw new ArgumentException(Properties.Resources.Definition_InvalidLabel_Message, nameof(format)) : format;

		public override string ToString() => $"{this.Font} {this.FontSize} {this.Alignment}".Trim();
	}
}
