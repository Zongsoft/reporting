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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Expressions;

namespace Zongsoft.Reporting.Rendering.Layout;

partial class ReportLayout
{
	partial class Session
	{
		#region 私有变量
		private readonly Dictionary<string, Dictionary<string, int>> _columns = new(StringComparer.Ordinal);
		private readonly Dictionary<(string, string, AggregateFunction), object?> _totals = [];
		#endregion

		#region 整行分页
		private void PlaceTable(ComponentDefinition.Table table, int gap)
		{
			string? format = this.Format(table.Style, _context);
			int left = _current.Left + table.Box.X;
			var header = this.MeasureRow(table, ReportElement.TextKind.TableHeader, format);
			bool first = true;

			foreach(var row in this.Rows(table, format))
			{
				_cancellation.ThrowIfCancellationRequested();

				// 首行与表头一起试放。余量不足时只尝试一次新页，超高行在 Position 前拒绝。
				bool repeat = !first && table.RepeatHeader && row.Height > _current.Remaining;
				int heading = first || repeat ? header.Height : 0;

				if(row.Height > _current.Capacity - heading)
					throw Overflow(table.Name);

				int top = this.Position(table.Name, heading + row.Height, first ? gap : 0);
				if(heading != 0)
					this.PlaceRow(table.Name, header, left, top, repeat);

				this.PlaceRow(table.Name, row, left, top + heading, false);
				first = false;
			}

			if(first)
			{
				int top = this.Position(table.Name, header.Height, gap);
				this.PlaceRow(table.Name, header, left, top, false);
			}
		}

		private void PlaceRow(string name, Row row, int left, int top, bool repeat)
		{
			foreach(var cell in row.Cells)
			{
				var element = cell.Place(name, left, top, row.Height, row.Kind);
				if(repeat)
					_budget.Element(element.Value);

				_current.Elements.Add(element);
				left += cell.Width;
			}
		}
		#endregion

		#region 表格行
		private IEnumerable<Row> Rows(ComponentDefinition.Table table, string? format)
		{
			foreach(var batch in _results[table.ResultName])
			{
				for(int i = 0; i < batch.Rows.Length; i++)
					yield return this.MeasureRow(table, ReportElement.TextKind.TableCell, format, batch, i);
			}

			if(table.Columns.Any(column => column.Total.HasValue))
				yield return this.MeasureRow(table, ReportElement.TextKind.TableTotal, format);
		}

		private Row MeasureRow(ComponentDefinition.Table table, ReportElement.TextKind kind, string? format, RecordBatch? batch = null, int index = -1)
		{
			_budget.Reserve(64L + table.Columns.Length * 8L);
			var cells = new Cell[table.Columns.Length];
			var columns = this.Columns(table.ResultName);
			ReportExpression.Context? context = null;
			int height = 0;

			for(int i = 0; i < cells.Length; i++)
			{
				_cancellation.ThrowIfCancellationRequested();
				var column = table.Columns[i];
				var style = column.Style;
				string value;

				if(kind == ReportElement.TextKind.TableHeader)
					value = column.Label;
				else if(batch != null)
				{
					var field = batch.Rows[index][columns[column.Field]];
					string? current = format;

					if(style?.Format != null)
					{
						context ??= _context.WithRow(table.ResultName, batch, index);
						current = this.Format(style, context);
					}

					value = ReportExpression.Format(field, current, _culture);
				}
				else if(column.Total is AggregateFunction aggregate)
				{
					// 明细行公式不能借用最后一行来格式化合计。
					var current = style?.Format is ReportValue<string>.Literal literal ? literal.Value : format;
					value = ReportExpression.Format(this.Aggregate(table.ResultName, column.Field, aggregate), current, _culture);
				}
				else
					value = string.Empty;

				cells[i] = this.Measure(table.Name, value, column.Width, style, table.Style);
				height = Math.Max(height, cells[i].Height);
			}

			return new Row(cells, height, kind);
		}

		private Dictionary<string, int> Columns(string name)
		{
			if(_columns.TryGetValue(name, out var columns))
				return columns;

			var fields = _results[name][0].Schema.Fields;
			columns = new(fields.Length, StringComparer.Ordinal);

			for(int i = 0; i < fields.Length; i++)
				columns.Add(fields[i].Name, i);

			_columns.Add(name, columns);
			return columns;
		}
		#endregion

		#region 汇总
		private object? Aggregate(string result, string field, AggregateFunction function)
		{
			var key = (result, field, function);
			if(_totals.TryGetValue(key, out var total))
				return total;

			_budget.Reserve(192);
			int index = this.Columns(result)[field];
			long count = 0;
			decimal sum = 0;

			foreach(var batch in _results[result])
			{
				foreach(var row in batch.Rows)
				{
					_cancellation.ThrowIfCancellationRequested();
					if(row[index] is not object value)
						continue;

					count++;
					switch(function)
					{
						case AggregateFunction.Sum:
						case AggregateFunction.Average:
							sum += value is long integer ? integer : (decimal)value;
							break;
						case AggregateFunction.Minimum:
							if(total == null || Compare(value, total) < 0)
								total = value;

							break;
						case AggregateFunction.Maximum:
							if(total == null || Compare(value, total) > 0)
								total = value;

							break;
					}
				}
			}

			total = function switch
			{
				AggregateFunction.Count => count,
				AggregateFunction.Sum when count != 0 => sum,
				AggregateFunction.Average when count != 0 => sum / count,
				_ => total,
			};

			_totals.Add(key, total);
			return total;
		}

		private static int Compare(object value, object other) => value is string text ?
			string.CompareOrdinal(text, (string)other) : ((IComparable)value).CompareTo(other);
		#endregion

		#region 嵌套类型
		private sealed class Row(Cell[] cells, int height, ReportElement.TextKind kind)
		{
			internal Cell[] Cells { get; } = cells;
			internal int Height { get; } = height;
			internal ReportElement.TextKind Kind { get; } = kind;
		}
		#endregion
	}
}
