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

using System.Text;
using System.Globalization;

using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Expressions;

namespace Zongsoft.Reporting.Rendering.Layout;

partial class ReportLayout
{
	partial class Session
	{
		#region 文本与卡片
		private ReportElement.Text Text(ComponentDefinition item, ReportExpression.Context context, int left, int top, bool fixedHeight)
		{
			_cancellation.ThrowIfCancellationRequested();
			ReportElement.TextKind kind;
			ComponentDefinition.StyleSettings? style;
			string value;

			switch(item)
			{
				case ComponentDefinition.TextBox text:
					kind = ReportElement.TextKind.TextBox;
					style = text.Style;
					value = ReportExpression.Format(_plan.Evaluate(text.Value, context, _cancellation), this.Format(style, context), _culture);
					break;
				case ComponentDefinition.Card card:
					kind = ReportElement.TextKind.Card;
					style = card.Style;
					var total = this.Aggregate(card.ResultName, card.Field, card.Aggregate);
					value = card.Label + " " + ReportExpression.Format(total, this.Format(style, context), _culture);
					break;
				default:
					throw Unsupported(item.Name);
			}

			var cell = this.Measure(item.Name, value, item.Box.Width, style);
			if(fixedHeight && cell.Height > item.Box.Height)
				throw Overflow(item.Name);

			return cell.Place(item.Name, left, top, Math.Max(item.Box.Height, cell.Height), kind);
		}

		private string? Format(ComponentDefinition.StyleSettings? style, ReportExpression.Context context) =>
			style?.Format == null ? null : _plan.Evaluate(style.Format, context, _cancellation);
		#endregion

		#region 文字度量
		// 固定字格的行高为字号的 5/4。按完整字素断行，ASCII 半格，其他字素一格。
		private Cell Measure(string name, string value, int width, ComponentDefinition.StyleSettings? style, ComponentDefinition.StyleSettings? inherited = null)
		{
			if(value.Length > 65536)
				throw Limit();

			int size = style?.FontSize ?? inherited?.FontSize ?? 4000;
			long lineHeight = (size * 5L + 3) / 4;
			long extent = 0;
			int lines = 1;

			var text = new StringBuilder(value.Length);
			for(int i = 0; i < value.Length;)
			{
				int length = StringInfo.GetNextTextElementLength(value.AsSpan(i));
				char first = value[i];

				if(first is '\r' or '\n')
				{
					text.Append('\n');
					extent = 0;
					lines++;
				}
				else
				{
					long advance = first == '\t' ? size * 4L : char.IsAscii(first) ? size : size * 2L;
					if(advance > width * 2L)
						throw Overflow(name);

					if(extent + advance > width * 2L)
					{
						text.Append('\n');
						extent = 0;
						lines++;
					}

					extent += advance;
					if(first == '\t')
						text.Append(' ', 4);
					else
						text.Append(value, i, length);
				}

				i += length;
			}

			if(lineHeight * lines > int.MaxValue)
				throw Overflow(name);

			var content = text.ToString();
			_budget.Element(content);
			return new Cell(content, width, size, (int)lineHeight, lines, style, inherited);
		}
		#endregion

		#region 嵌套类型
		private sealed class Cell(string value, int width, int size, int lineHeight, int lines,
			ComponentDefinition.StyleSettings? style, ComponentDefinition.StyleSettings? inherited)
		{
			internal int Width { get; } = width;
			internal int Height { get; } = lineHeight * lines;

			internal ReportElement.Text Place(string name, int left, int top, int height, ReportElement.TextKind kind) =>
				new(name, left, top, this.Width, height, kind, value, style?.Font ?? inherited?.Font ?? "monospace", size, lineHeight,
					style?.Alignment ?? inherited?.Alignment ?? ComponentDefinition.Alignment.Left, style?.Color ?? inherited?.Color,
					style?.Background ?? inherited?.Background);
		}
		#endregion
	}
}
