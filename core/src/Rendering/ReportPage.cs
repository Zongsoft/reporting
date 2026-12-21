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

using System.Collections.Immutable;

namespace Zongsoft.Reporting.Rendering;

/// <summary>表示按阅读顺序生成的一张物理页。</summary>
/// <param name="number">从一开始的页码。</param>
/// <param name="width">以微米为单位的页面宽度。</param>
/// <param name="height">以微米为单位的页面高度。</param>
/// <param name="elements">按绘制顺序排列的页面片段。</param>
public sealed class ReportPage(int number, int width, int height, ImmutableArray<ReportElement> elements) : IEquatable<ReportPage>
{
	/// <summary>获取从一开始的页码。</summary>
	public int Number { get; } = number;
	/// <summary>获取以微米为单位的页面宽度。</summary>
	public int Width { get; } = width;
	/// <summary>获取以微米为单位的页面高度。</summary>
	public int Height { get; } = height;
	/// <summary>获取按绘制顺序排列的页面片段。</summary>
	public ImmutableArray<ReportElement> Elements { get; } = elements;

	public bool Equals(ReportPage? other) => other is not null &&
		this.Number == other.Number && this.Width == other.Width &&
		this.Height == other.Height && this.Elements == other.Elements;
	public override bool Equals(object? obj) => obj is ReportPage other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Number, this.Width, this.Height, this.Elements);
	public override string ToString() => $"#{this.Number} ({this.Width}×{this.Height})";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(ReportPage? left, ReportPage? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(ReportPage? left, ReportPage? right) => !(left == right);
}
