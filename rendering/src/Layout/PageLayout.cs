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
using System.Runtime.CompilerServices;

namespace Zongsoft.Reporting.Rendering.Layout;

/// <summary>按顺序对已度量的整行组件分页。尺寸单位为微米，行不可拆分。</summary>
public static class PageLayout
{
	/// <summary>保留组件的横向位置，按行高计算页内纵坐标。空输入不生成页面。</summary>
	/// <param name="rows">按阅读顺序提供的已度量片段，分页不会改写原片段。</param>
	/// <param name="width">页面可用宽度，单位为微米。</param>
	/// <param name="height">页面可用高度，单位为微米。</param>
	/// <param name="cancellation">取消读取及分页的信号。</param>
	/// <returns>枚举时逐页生成的物理页序列。</returns>
	public static async IAsyncEnumerable<ReportPage> PaginateAsync(IAsyncEnumerable<ReportElement> rows,
		int width, int height, [EnumeratorCancellation] CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(rows);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
		cancellation.ThrowIfCancellationRequested();

		var elements = ImmutableArray.CreateBuilder<ReportElement>();
		int top = 0, number = 1;

		await foreach(var row in rows.WithCancellation(cancellation))
		{
			cancellation.ThrowIfCancellationRequested();
			ArgumentNullException.ThrowIfNull(row);
			ArgumentOutOfRangeException.ThrowIfNegative(row.Left);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(row.Width);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(row.Height);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(row.Width, width - row.Left);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(row.Height, height);

			if(row.Height > height - top)
			{
				yield return new ReportPage(number++, width, height, elements.ToImmutable());
				cancellation.ThrowIfCancellationRequested();
				elements.Clear();
				top = 0;
			}

			elements.Add(row.WithTop(top));
			top += row.Height;
		}

		cancellation.ThrowIfCancellationRequested();
		if(elements.Count > 0)
			yield return new ReportPage(number, width, height, elements.ToImmutable());
	}
}
