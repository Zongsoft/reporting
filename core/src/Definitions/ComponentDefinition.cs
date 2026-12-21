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

/// <summary>表示报表区段中一个具有名称和相对位置的组件。</summary>
public abstract partial class ComponentDefinition
{
	#region 静态变量
	private static readonly ReportValue<bool>.Literal _visible = new(true);
	#endregion

	#region 构造函数
	private ComponentDefinition(string name, Bounds box, ReportValue<bool>? visible)
	{
		if(box.Width <= 0 || box.Height <= 0)
			throw new ArgumentOutOfRangeException(nameof(box));

		this.Name = DefinitionUtility.Name(name);
		this.Box = box;
		this.Visible = visible ?? _visible;
	}
	#endregion

	#region 公共属性
	/// <summary>获取全篇唯一的组件名称。</summary>
	public string Name { get; }
	/// <summary>获取相对于区段左上角的位置和尺寸。</summary>
	public Bounds Box { get; }
	/// <summary>获取组件是否可见的布尔字面值或公式。未指定时始终可见。</summary>
	public ReportValue<bool> Visible { get; }
	#endregion

	#region 公共方法
	/// <summary>替换组件的位置和尺寸，保留组件名称及其余设置。</summary>
	/// <param name="box">新的区段内矩形范围。</param>
	/// <returns>使用新位置和尺寸的同类型组件。</returns>
	public abstract ComponentDefinition WithBox(Bounds box);
	#endregion

	#region 重写方法
	public override string ToString() => $"{this.Name} ({this.Box})";
	#endregion

	#region 嵌套类型
	/// <summary>以整数微米表示组件在区段中的矩形范围。</summary>
	public readonly struct Bounds : IEquatable<Bounds>
	{
		#region 构造函数
		/// <summary>指定组件的左上角和尺寸。</summary>
		/// <param name="x">水平偏移。</param>
		/// <param name="y">垂直偏移。</param>
		/// <param name="width">宽度。</param>
		/// <param name="height">高度。</param>
		public Bounds(int x, int y, int width, int height)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(x);
			ArgumentOutOfRangeException.ThrowIfNegative(y);
			this.X = x;
			this.Y = y;
			this.Width = DefinitionUtility.Positive(width);
			this.Height = DefinitionUtility.Positive(height);
		}
		#endregion

		#region 公共属性
		/// <summary>获取水平偏移。</summary>
		public int X { get; }
		/// <summary>获取垂直偏移。</summary>
		public int Y { get; }
		/// <summary>获取宽度。</summary>
		public int Width { get; }
		/// <summary>获取高度。</summary>
		public int Height { get; }
		#endregion

		#region 重写方法
		public bool Equals(Bounds other) => this.X == other.X && this.Y == other.Y && this.Width == other.Width && this.Height == other.Height;
		public override bool Equals(object? obj) => obj is Bounds other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.X, this.Y, this.Width, this.Height);
		public override string ToString() => $"({this.X},{this.Y}) {this.Width}x{this.Height}";

		/// <summary>比较两个矩形是否相等。</summary>
		/// <param name="left">左侧矩形。</param>
		/// <param name="right">右侧矩形。</param>
		/// <returns>位置和尺寸相同时为真。</returns>
		public static bool operator ==(Bounds left, Bounds right) => left.Equals(right);

		/// <summary>比较两个矩形是否不同。</summary>
		/// <param name="left">左侧矩形。</param>
		/// <param name="right">右侧矩形。</param>
		/// <returns>位置或尺寸不同时为真。</returns>
		public static bool operator !=(Bounds left, Bounds right) => !left.Equals(right);
		#endregion
	}
	#endregion
}
