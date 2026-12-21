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

partial class ReportDefinition
{
	/// <summary>表示使用同一纸张和页边距的一节报表。</summary>
	/// <param name="name">节名称。</param>
	/// <param name="page">纸张及页边距。</param>
	/// <param name="body">必需的正文。</param>
	/// <param name="pageHeader">每页重复的页头。</param>
	/// <param name="pageFooter">每页重复的页尾。</param>
	public sealed class Section(string name, Section.PageSettings page, Band body, Band? pageHeader = null, Band? pageFooter = null)
	{
		#region 公共属性
		/// <summary>获取节名称。</summary>
		public string Name { get; } = DefinitionUtility.Name(name);
		/// <summary>获取页面设置。</summary>
		public PageSettings Page { get; } = page ?? throw new ArgumentNullException(nameof(page));
		/// <summary>获取页头。</summary>
		public Band? PageHeader { get; } = pageHeader;
		/// <summary>获取正文。</summary>
		public Band Body { get; } = body ?? throw new ArgumentNullException(nameof(body));
		/// <summary>获取页尾。</summary>
		public Band? PageFooter { get; } = pageFooter;
		#endregion

		#region 公共方法
		/// <summary>替换页面设置，保留正文和页头页尾。</summary>
		/// <param name="page">新的页面设置。</param>
		/// <returns>使用新页面设置的节。</returns>
		public Section WithPage(PageSettings page) => new(this.Name, page, this.Body, this.PageHeader, this.PageFooter);

		/// <summary>替换当前节的正文。</summary>
		/// <param name="body">新的正文。</param>
		/// <returns>包含新正文的节。</returns>
		public Section WithBody(Band body) => new(this.Name, this.Page, body, this.PageHeader, this.PageFooter);

		/// <summary>替换或移除页头。</summary>
		/// <param name="pageHeader">新的页头，空值表示移除。</param>
		/// <returns>更新后的节。</returns>
		public Section WithPageHeader(Band? pageHeader) => new(this.Name, this.Page, this.Body, pageHeader, this.PageFooter);

		/// <summary>替换或移除页尾。</summary>
		/// <param name="pageFooter">新的页尾，空值表示移除。</param>
		/// <returns>更新后的节。</returns>
		public Section WithPageFooter(Band? pageFooter) => new(this.Name, this.Page, this.Body, this.PageHeader, pageFooter);
		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Name} ({this.Page})";
		#endregion

		#region 嵌套类型
		/// <summary>表示以整数微米计量的纸张与页边距。</summary>
		public sealed class PageSettings
		{
			#region 构造函数
			/// <summary>创建具有有效内容区域的页面设置。</summary>
			/// <param name="width">纸张宽度。</param>
			/// <param name="height">纸张高度。</param>
			/// <param name="marginTop">上边距。</param>
			/// <param name="marginRight">右边距。</param>
			/// <param name="marginBottom">下边距。</param>
			/// <param name="marginLeft">左边距。</param>
			public PageSettings(int width, int height, int marginTop = 0, int marginRight = 0, int marginBottom = 0, int marginLeft = 0)
			{
				ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
				ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
				ArgumentOutOfRangeException.ThrowIfNegative(marginTop);
				ArgumentOutOfRangeException.ThrowIfNegative(marginRight);
				ArgumentOutOfRangeException.ThrowIfNegative(marginBottom);
				ArgumentOutOfRangeException.ThrowIfNegative(marginLeft);

				if(!Fits(width, marginLeft, marginRight) || !Fits(height, marginTop, marginBottom))
					throw new ArgumentException(Properties.Resources.Definition_Layout_Message);

				this.Width = width;
				this.Height = height;
				this.MarginTop = marginTop;
				this.MarginRight = marginRight;
				this.MarginBottom = marginBottom;
				this.MarginLeft = marginLeft;
			}
			#endregion

			#region 公共属性
			/// <summary>获取纸张宽度。</summary>
			public int Width { get; }
			/// <summary>获取纸张高度。</summary>
			public int Height { get; }
			/// <summary>获取上边距。</summary>
			public int MarginTop { get; }
			/// <summary>获取右边距。</summary>
			public int MarginRight { get; }
			/// <summary>获取下边距。</summary>
			public int MarginBottom { get; }
			/// <summary>获取左边距。</summary>
			public int MarginLeft { get; }
			#endregion

			#region 内部方法
			internal static bool Fits(int extent, int first, int second) => (long)first + second < extent;
			#endregion

			#region 重写方法
			public override string ToString() => $"{this.Width}x{this.Height}";
			#endregion
		}
		#endregion
	}

	/// <summary>表示报表头、报表尾、页头、页尾或正文中的一个区段。</summary>
	/// <param name="height">区段的设计高度，单位为微米。</param>
	/// <param name="items">按绘制顺序排列的非空组件序列。</param>
	public sealed class Band(int height, IEnumerable<ComponentDefinition> items)
	{
		#region 公共属性
		/// <summary>获取区段的设计高度。</summary>
		public int Height { get; } = DefinitionUtility.Positive(height);
		/// <summary>获取按绘制顺序排列的组件。</summary>
		public NamedCollection<ComponentDefinition> Items { get; } = new(DefinitionUtility.Snapshot(items), item => item.Name);
		#endregion

		#region 公共方法
		/// <summary>替换区段中的全部组件。</summary>
		/// <param name="items">新的组件序列。</param>
		/// <returns>高度不变的新区段。</returns>
		public Band WithItems(IEnumerable<ComponentDefinition> items) => new(this.Height, items);
		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Items} ({this.Height})";
		#endregion
	}
}
