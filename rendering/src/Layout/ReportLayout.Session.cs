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

using System.Globalization;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Expressions;

namespace Zongsoft.Reporting.Rendering.Layout;

partial class ReportLayout
{
	private sealed partial class Session
	{
		#region 私有变量
		private readonly ReportPlan _plan;
		private readonly ReportExpression.Context _context;
		private readonly Dictionary<string, IReadOnlyList<RecordBatch>> _results;
		private readonly CultureInfo _culture;
		private readonly Budget _budget;
		private readonly CancellationToken _cancellation;
		private readonly List<Sheet> _sheets = [];
		private Sheet _current = null!;
		#endregion

		#region 构造函数
		internal Session(ReportPlan plan, Dictionary<string, IReadOnlyList<RecordBatch>> results, ReportExpression.Context context,
			Budget budget, CancellationToken cancellation)
		{
			_plan = plan;
			_context = context;
			_results = results;
			_culture = CultureInfo.GetCultureInfo(plan.Definition.Culture);
			_budget = budget;
			_cancellation = cancellation;
		}
		#endregion

		#region 分页方法
		internal IEnumerable<ReportPage> Paginate()
		{
			var definition = _plan.Definition;
			foreach(var section in definition.Sections)
			{
				this.NewPage(section);

				if(section == definition.Sections[0])
					this.PlaceBand(definition.ReportHeader);

				this.PlaceBody(section.Body);

				if(section == definition.Sections[^1])
					this.PlaceBand(definition.ReportFooter);
			}

			// 页头尾占用固定高度。总页数确定后再求值，页码不会反过来影响断页。
			for(int i = 0; i < _sheets.Count; i++)
			{
				_cancellation.ThrowIfCancellationRequested();
				var sheet = _sheets[i];
				var section = sheet.Section;
				var page = section.Page;
				var context = _context.WithPage(i + 1, _sheets.Count);
				var elements = ImmutableArray.CreateBuilder<ReportElement>();

				if(section.PageHeader != null)
					elements.AddRange(this.Fixed(section.PageHeader, context, page.MarginLeft, page.MarginTop));

				elements.AddRange(sheet.Elements);
				if(section.PageFooter != null)
					elements.AddRange(this.Fixed(section.PageFooter, context, page.MarginLeft, sheet.Bottom));

				yield return new ReportPage(i + 1, page.Width, page.Height, elements.DrainToImmutable());
			}
		}

		private void NewPage(ReportDefinition.Section section)
		{
			_cancellation.ThrowIfCancellationRequested();
			_budget.Page();
			_current = new Sheet(section);
			_sheets.Add(_current);
		}

		private int Position(string name, int height, int gap)
		{
			if(height > _current.Capacity)
				throw Overflow(name);

			if(height > _current.Remaining - gap)
			{
				if(_current.Remaining != _current.Capacity)
					this.NewPage(_current.Section);

				gap = 0;
			}

			var top = _current.Top + gap;
			_current.Top = top + height;
			return top;
		}
		#endregion

		#region 区段定位
		private void PlaceBand(ReportDefinition.Band? band)
		{
			if(band == null)
				return;

			var elements = this.Fixed(band, _context, _current.Left, 0);
			if(elements.Count == 0)
				return;

			int top = this.Position(elements[0].ComponentId, band.Height, 0);

			foreach(var element in elements)
				_current.Elements.Add(element.WithTop(top + element.Top));
		}

		private List<ReportElement> Fixed(ReportDefinition.Band band, ReportExpression.Context context, int left, int top)
		{
			var elements = new List<ReportElement>();
			foreach(var item in band.Items)
			{
				_cancellation.ThrowIfCancellationRequested();
				if(!_plan.Evaluate(item.Visible, context, _cancellation))
					continue;

				var element = this.Text(item, context, left + item.Box.X, top + item.Box.Y, true);
				Add(elements, element);
			}

			return elements;
		}

		private void PlaceBody(ReportDefinition.Band band)
		{
			_budget.Reserve(band.Items.Count * 64L);
			var items = band.Items.Where(item => _plan.Evaluate(item.Visible, _context, _cancellation)).OrderBy(item => item.Box.Y).ToArray();
			int previous = 0;

			// 同一水平带的并排文字共同占用实测高度，后续组件保留设计间隔。
			for(int i = 0; i < items.Length;)
			{
				_cancellation.ThrowIfCancellationRequested();
				int start = items[i].Box.Y;
				int gap = start - previous;
				previous = start + items[i].Box.Height;

				if(items[i] is ComponentDefinition.Table table)
				{
					if(table.GroupBy != null || i + 1 < items.Length && items[i + 1].Box.Y < previous)
						throw Unsupported(table.Name);

					this.PlaceTable(table, gap);
					i++;
					continue;
				}

				var elements = new List<ReportElement>();
				int height = 0;

				while(i < items.Length && items[i].Box.Y < previous)
				{
					var item = items[i++];
					var box = item.Box;
					var element = this.Text(item, _context, _current.Left + box.X, box.Y - start, false);
					Add(elements, element);
					previous = Math.Max(previous, box.Y + box.Height);
					height = Math.Max(height, checked(element.Top + element.Height));
				}

				int top = this.Position(elements[0].ComponentId, height, gap);
				foreach(var element in elements)
					_current.Elements.Add(element.WithTop(top + element.Top));
			}
		}

		private static void Add(List<ReportElement> elements, ReportElement element)
		{
			foreach(var other in elements)
			{
				if(other.Left < element.Left + element.Width && element.Left < other.Left + other.Width &&
					other.Top < (long)element.Top + element.Height && element.Top < (long)other.Top + other.Height)
					throw Overflow(element.ComponentId);
			}

			elements.Add(element);
		}
		#endregion

		#region 嵌套类型
		private sealed class Sheet(ReportDefinition.Section section)
		{
			internal ReportDefinition.Section Section { get; } = section;
			internal List<ReportElement> Elements { get; } = [];
			internal int Top { get; set; } = section.Page.MarginTop + (section.PageHeader?.Height ?? 0);
			internal int Bottom { get; } = section.Page.Height - section.Page.MarginBottom - (section.PageFooter?.Height ?? 0);
			internal int Left => this.Section.Page.MarginLeft;
			internal int Remaining => this.Bottom - this.Top;
			internal int Capacity => this.Bottom - this.Section.Page.MarginTop - (this.Section.PageHeader?.Height ?? 0);
		}
		#endregion
	}
}
