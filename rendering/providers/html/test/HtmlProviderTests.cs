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

using System.Net;
using System.Text;
using System.Globalization;

using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Rendering.Html;

namespace Zongsoft.Reporting.Rendering.Html.Tests;

public class HtmlProviderTests
{
	#region 版面与编码
	[Fact]
	public async Task RendersPhysicalPagesInOrderWithInvariantDimensionsAndEscapedContent()
	{
		var first = new ReportElement.Text("title", 12345, 1, 42000, 9000, ReportElement.TextKind.TextBox,
			"区域日报\n<script>alert(1)</script>&", "X';background:url(https://x)\n\"><script>", 3500, 4500,
			ComponentDefinition.Alignment.Center, "#112233", "#ABCDEF");
		var second = new ReportElement.Text("sum", 0, 5000, 8000, 5000, ReportElement.TextKind.TableTotal, "5", "宋体", 4000, 5000,
			ComponentDefinition.Alignment.Right);
		ReportPage[] pages = [new(1, 210000, 297000, [first]), new(2, 297000, 210000, [second])];
		using var destination = new MemoryStream();
		var culture = CultureInfo.CurrentCulture;

		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
			await HtmlProvider.Output.WriteAsync(pages.ToAsyncEnumerable(), destination, TestContext.Current.CancellationToken);
		}
		finally
		{
			CultureInfo.CurrentCulture = culture;
		}

		Assert.Equal("html", HtmlProvider.Output.Format);
		Assert.True(destination.CanWrite);
		var html = Encoding.UTF8.GetString(destination.ToArray());
		Assert.StartsWith("<!doctype html>", html);
		Assert.Contains("default-src 'none'", html);
		Assert.Contains("white-space:pre", html);
		Assert.Contains("break-before:page", html);
		Assert.Contains("@page p1{size:210mm 297mm;margin:0}", html);
		Assert.Contains("@page p2{size:297mm 210mm;margin:0}", html);
		Assert.Contains("data-page=\"1\"", html);
		Assert.True(html.IndexOf("data-page=\"1\"", StringComparison.Ordinal) < html.IndexOf("data-page=\"2\"", StringComparison.Ordinal));
		Assert.Contains("data-page-count=\"2\"", html);
		Assert.Contains("left:12.345mm;top:0.001mm;width:42mm;height:9mm;", html);
		Assert.Contains("font-size:3.5mm;line-height:4.5mm;text-align:center;", html);
		Assert.Contains("color:#112233;background-color:#ABCDEF;", html);
		Assert.Contains("区域日报\n&lt;script&gt;alert(1)&lt;/script&gt;&amp;", html);
		Assert.Contains("font-family:'X\\27 ", html);
		Assert.DoesNotContain("<script>", html);
		Assert.DoesNotContain("url(", html);
		Assert.Contains("data-kind=\"TableTotal\" data-component=\"sum\"", html);
		Assert.Contains("font-family:'宋体'", html);
		Assert.Contains("text-align:right;\">5</div>", html);
		Assert.EndsWith("</body></html>", html);
	}

	[Fact]
	public async Task EncodesUnicodeAcrossChunkBoundariesAndPreservesManualLineBreaks()
	{
		var value = new string('x', 4095) + "🌏<&\n区域";
		var element = new ReportElement.Text("text", 0, 0, 100, 100, ReportElement.TextKind.Card, value, "宋体", 10, 10);
		var page = new ReportPage(1, 100, 100, [element]);
		using var destination = new MemoryStream();
		await HtmlProvider.Output.WriteAsync(new[] { page }.ToAsyncEnumerable(), destination, TestContext.Current.CancellationToken);
		Assert.Contains(value, WebUtility.HtmlDecode(Encoding.UTF8.GetString(destination.ToArray())));
	}

	[Fact]
	public async Task EmptyLayoutDoesNotInventAPage()
	{
		using var destination = new MemoryStream();
		await HtmlProvider.Output.WriteAsync(AsyncEnumerable.Empty<ReportPage>(), destination, TestContext.Current.CancellationToken);
		var html = Encoding.UTF8.GetString(destination.ToArray());
		Assert.DoesNotContain("<section", html);
		Assert.Contains("data-page-count=\"0\"", html);
	}
	#endregion

	#region 异常与取消
	[Fact]
	public async Task RejectsUnknownElementsInvalidPositionsAndMissingPages()
	{
		var token = TestContext.Current.CancellationToken;
		var text = new ReportElement.Text("text", 0, 0, 100, 100, ReportElement.TextKind.Card, "x", "宋体", 10, 10);
		await Assert.ThrowsAsync<NotSupportedException>(() => WriteAsync(new ReportPage(1, 100, 100, [new Unknown()])));
		await Assert.ThrowsAsync<InvalidDataException>(() => WriteAsync(new ReportPage(1, 100, 100, [text.WithTop(1)])));
		await Assert.ThrowsAsync<InvalidDataException>(() => WriteAsync(new ReportPage(2, 100, 100, [text])));

		async Task WriteAsync(ReportPage page)
		{
			using var destination = new MemoryStream();
			await HtmlProvider.Output.WriteAsync(new[] { page }.ToAsyncEnumerable(), destination, token);
		}
	}

	[Fact]
	public async Task CancellationClosesThePageIteratorWithoutClosingOrFinishingTheDocument()
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		using var destination = new MemoryStream();
		int closed = 0;
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HtmlProvider.Output.WriteAsync(PagesAsync(), destination, stop.Token).AsTask());
		Assert.True(destination.CanWrite);
		Assert.Equal(1, closed);
		var html = Encoding.UTF8.GetString(destination.ToArray());
		Assert.Contains("data-page=\"1\"", html);
		Assert.DoesNotContain("data-page=\"2\"", html);
		Assert.DoesNotContain("</html>", html);

		async IAsyncEnumerable<ReportPage> PagesAsync()
		{
			try
			{
				yield return new ReportPage(1, 100, 100, []);
				await stop.CancelAsync();
				yield return new ReportPage(2, 100, 100, []);
			}
			finally
			{
				closed++;
			}
		}
	}
	#endregion

	#region 嵌套类型
	private sealed class Unknown() : ReportElement("unknown", 0, 0, 1, 1) { }
	#endregion
}
