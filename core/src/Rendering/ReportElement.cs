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

namespace Zongsoft.Reporting.Rendering;

/// <summary>表示组件在物理页上的片段。派生类型如增加参与比较的状态，应同时扩展相等与哈希规则。</summary>
/// <param name="componentId">生成片段的组件标识。</param>
/// <param name="left">左边缘在页内的横坐标，单位为微米。</param>
/// <param name="top">上边缘在页内的纵坐标，单位为微米。</param>
/// <param name="width">以微米为单位的片段宽度。</param>
/// <param name="height">以微米为单位的片段高度。</param>
public abstract partial class ReportElement(string componentId, int left, int top, int width, int height) : IEquatable<ReportElement>
{
	#region 公共属性
	/// <summary>获取生成片段的组件标识。</summary>
	public string ComponentId { get; } = componentId;
	/// <summary>获取左边缘在页内的横坐标，单位为微米。</summary>
	public int Left { get; } = left;
	/// <summary>获取上边缘在页内的纵坐标，单位为微米。</summary>
	public int Top { get; private set; } = top;
	/// <summary>获取以微米为单位的片段宽度。</summary>
	public int Width { get; } = width;
	/// <summary>获取以微米为单位的片段高度。</summary>
	public int Height { get; } = height;
	#endregion

	#region 公共方法
	/// <summary>复制当前片段并指定副本在新页面上的纵坐标。</summary>
	/// <param name="top">新片段上边缘的纵坐标，单位为微米。</param>
	/// <returns>保留派生类型和其他字段的浅副本，原实例的位置保持不变。</returns>
	public ReportElement WithTop(int top)
	{
		var element = (ReportElement)this.MemberwiseClone();
		element.Top = top;
		return element;
	}
	#endregion

	#region 重写方法
	public virtual bool Equals(ReportElement? other) => other is not null && this.GetType() == other.GetType() &&
		this.ComponentId == other.ComponentId && this.Left == other.Left && this.Top == other.Top &&
		this.Width == other.Width && this.Height == other.Height;
	public override bool Equals(object? obj) => obj is ReportElement other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.GetType(), this.ComponentId, this.Left, this.Top, this.Width, this.Height);
	public override string ToString() => $"{this.ComponentId} ({this.Left},{this.Top}) {this.Width}×{this.Height}";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(ReportElement? left, ReportElement? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(ReportElement? left, ReportElement? right) => !(left == right);
	#endregion
}
