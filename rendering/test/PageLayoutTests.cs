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

using Zongsoft.Reporting.Rendering.Layout;

namespace Zongsoft.Reporting.Rendering.Tests;

public class PageLayoutTests
{
	[Fact]
	public async Task ExactFitAndNextPageKeepReadingOrder()
	{
		var token = TestContext.Current.CancellationToken;
		ReportElement[] rows = [new Row("a", 20), new Row("b", 80), new Row("c", 100)];
		var pages = await PageLayout.PaginateAsync(rows.ToAsyncEnumerable(), 100, 100, token).ToListAsync(token);

		Assert.Equal(2, pages.Count);
		Assert.Equal(1, pages[0].Number);
		Assert.Equal(2, pages[1].Number);
		var moved = Assert.IsType<Row>(pages[0].Elements[1]);
		Assert.NotSame(rows[1], moved);
		Assert.Equal(rows[1].ComponentId, moved.ComponentId);
		Assert.Equal(rows[1].Height, moved.Height);
		Assert.Equal(20, moved.Top);
		Assert.Equal(0, rows[1].Top);
		Assert.Equal("c", Assert.Single(pages[1].Elements).ComponentId);
		Assert.Equal(0, pages[1].Elements[0].Top);
	}

	[Fact]
	public async Task EmptyInputAndOversizedRowsCannotProduceBlankPages()
	{
		var token = TestContext.Current.CancellationToken;
		var empty = AsyncEnumerable.Empty<ReportElement>();
		Assert.Empty(await PageLayout.PaginateAsync(empty, 100, 100, token).ToListAsync(token));

		ReportElement[] rows = [new Row("oversized", 101)];
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
			await PageLayout.PaginateAsync(rows.ToAsyncEnumerable(), 100, 100, token).FirstAsync(token));
	}

	private sealed class Row(string id, int size) : ReportElement(id, 0, 0, 100, size);
}
