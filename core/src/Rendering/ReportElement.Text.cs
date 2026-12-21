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

using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Rendering;

partial class ReportElement
{
	/// <summary>标识文字片段在页面上的用途。</summary>
	public enum TextKind
	{
		/// <summary>文本框。</summary>
		TextBox,
		/// <summary>汇总指标卡。</summary>
		Card,
		/// <summary>表头单元格。</summary>
		TableHeader,
		/// <summary>明细单元格。</summary>
		TableCell,
		/// <summary>合计单元格。</summary>
		TableTotal,
	}

	/// <summary>已经完成断行和定位的文字片段，所有尺寸均为整数微米。</summary>
	public sealed class Text : ReportElement
	{
		#region 构造函数
		/// <summary>创建一个可直接绘制的文字片段。</summary>
		/// <param name="componentId">组件名称。</param>
		/// <param name="left">页内左边缘。</param>
		/// <param name="top">页内上边缘。</param>
		/// <param name="width">片段宽度。</param>
		/// <param name="height">片段高度。</param>
		/// <param name="kind">片段用途。</param>
		/// <param name="value">完成换行的纯文本。</param>
		/// <param name="font">字体名称。</param>
		/// <param name="fontSize">字号。</param>
		/// <param name="lineHeight">行高。</param>
		/// <param name="alignment">水平对齐方式。</param>
		/// <param name="color">可选的文字颜色。</param>
		/// <param name="background">可选的背景颜色。</param>
		public Text(string componentId, int left, int top, int width, int height, TextKind kind, string value,
			string font, int fontSize, int lineHeight, ComponentDefinition.Alignment alignment = ComponentDefinition.Alignment.Left,
			string? color = null, string? background = null) : base(DefinitionUtility.Name(componentId), left, top, width, height)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(left);
			ArgumentOutOfRangeException.ThrowIfNegative(top);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(lineHeight, height);

			this.Kind = DefinitionUtility.Defined(kind);
			this.Value = value ?? throw new ArgumentNullException(nameof(value));
			this.Font = DefinitionUtility.Label(font);
			this.FontSize = DefinitionUtility.Positive(fontSize);
			this.LineHeight = DefinitionUtility.Positive(lineHeight);
			this.Alignment = DefinitionUtility.Defined(alignment);
			this.Color = color == null ? null : DefinitionUtility.Color(color);
			this.Background = background == null ? null : DefinitionUtility.Color(background);
		}
		#endregion

		#region 公共属性
		/// <summary>获取片段用途。</summary>
		public TextKind Kind { get; }
		/// <summary>获取已按换行符 LF 分行的纯文本，输出时不再自动断行。</summary>
		public string Value { get; }
		/// <summary>获取字体名称。</summary>
		public string Font { get; }
		/// <summary>获取字号。</summary>
		public int FontSize { get; }
		/// <summary>获取行高。</summary>
		public int LineHeight { get; }
		/// <summary>获取水平对齐方式。</summary>
		public ComponentDefinition.Alignment Alignment { get; }
		/// <summary>获取文字颜色。</summary>
		public string? Color { get; }
		/// <summary>获取背景颜色。</summary>
		public string? Background { get; }
		#endregion

		#region 重写方法
		public override bool Equals(ReportElement? other) => other is Text text && base.Equals(text) &&
			this.Kind == text.Kind && this.Value == text.Value && this.Font == text.Font && this.FontSize == text.FontSize &&
			this.LineHeight == text.LineHeight && this.Alignment == text.Alignment && this.Color == text.Color && this.Background == text.Background;
		public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), this.Kind, this.Value, this.Font, this.FontSize,
			this.LineHeight, this.Alignment, HashCode.Combine(this.Color, this.Background));
		#endregion
	}
}
