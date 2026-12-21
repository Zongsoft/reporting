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

namespace Zongsoft.Reporting.Rendering.Html;

/// <summary>将排版完成的物理页依次写入独立的 HTML 文档。</summary>
public static class HtmlProvider
{
	#region 常量定义
	private const string HEADER = """
		<!doctype html>
		<html><head><meta charset="utf-8">
		<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
		<title></title>
		<style>
		body{margin:0}
		.page{position:relative;overflow:hidden;background:white;break-inside:avoid}
		.page~.page{break-before:page}
		.text{position:absolute;overflow:hidden;white-space:pre}
		@media screen{body{background:#eceff2}.page{margin:1rem auto;box-shadow:0 1px 4px #0002}}
		@media print{body{print-color-adjust:exact}}
		</style></head><body><main>
		""";
	#endregion

	#region 静态变量
	private static readonly string _header = HEADER.ReplaceLineEndings("\n");
	private static readonly UTF8Encoding _encoding = new(false, true);
	#endregion

	#region 公共属性
	/// <summary>获取以 UTF-8 写入页面的输出适配器。每次写入独立枚举页面，目标流由调用方管理。</summary>
	public static ReportOutput.Pages Output { get; } = new("html", WriteAsync);
	#endregion

	#region 私有方法
	private static async ValueTask WriteAsync(IAsyncEnumerable<ReportPage> pages, Stream destination, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(pages);
		ArgumentNullException.ThrowIfNull(destination);
		cancellation.ThrowIfCancellationRequested();

		int count = 0;
		await WriteAsync(_header, destination, cancellation);

		await foreach(var page in pages.WithCancellation(cancellation))
		{
			cancellation.ThrowIfCancellationRequested();

			count = checked(count + 1);
			if(page == null || page.Number != count || page.Width <= 0 || page.Height <= 0 || page.Elements.IsDefault)
				throw new InvalidDataException(Properties.Resources.Page_Invalid_Message);

			var width = Millimeters(page.Width);
			var height = Millimeters(page.Height);
			var number = page.Number.ToString(CultureInfo.InvariantCulture);
			await WriteAsync($"<style>@page p{number}{{size:{width} {height};margin:0}}</style>\n" +
				$"<section class=\"page\" data-page=\"{number}\" style=\"page:p{number};width:{width};height:{height}\">\n", destination, cancellation);

			foreach(var element in page.Elements)
			{
				cancellation.ThrowIfCancellationRequested();

				if(element is not ReportElement.Text text)
					throw new NotSupportedException(Properties.Resources.Page_Unsupported_Message);

				if(text.Top < 0 || text.Height > page.Height - text.Top || text.Width > page.Width - text.Left)
					throw new InvalidDataException(Properties.Resources.Page_Invalid_Message);

				await WriteElementAsync(text, destination, cancellation);
			}

			await WriteAsync("</section>\n", destination, cancellation);
		}

		await WriteAsync($"</main><output hidden data-page-count=\"{count.ToString(CultureInfo.InvariantCulture)}\"></output></body></html>", destination, cancellation);
	}

	private static async ValueTask WriteElementAsync(ReportElement.Text text, Stream destination, CancellationToken cancellation)
	{
		var style = $"left:{Millimeters(text.Left)};top:{Millimeters(text.Top)};width:{Millimeters(text.Width)};height:{Millimeters(text.Height)};" +
			$"font-family:{Font(text.Font)};font-size:{Millimeters(text.FontSize)};line-height:{Millimeters(text.LineHeight)};" +
			$"text-align:{text.Alignment.ToString().ToLowerInvariant()};";

		if(text.Color != null)
			style += $"color:{text.Color};";
		if(text.Background != null)
			style += $"background-color:{text.Background};";

		await WriteAsync($"<div class=\"text\" data-kind=\"{text.Kind}\" data-component=\"{WebUtility.HtmlEncode(text.ComponentId)}\" style=\"{style}\">",
			destination, cancellation);

		// 按块编码长文本，保留排版决定的换行，并且不在 UTF-16 代理项中间截断。
		int start = 0;
		while(start < text.Value.Length)
		{
			cancellation.ThrowIfCancellationRequested();
			int length = Math.Min(4096, text.Value.Length - start);
			if(length < text.Value.Length - start && char.IsHighSurrogate(text.Value[start + length - 1]))
				length--;

			await WriteAsync(WebUtility.HtmlEncode(text.Value.Substring(start, length)), destination, cancellation);
			start += length;
		}

		await WriteAsync("</div>\n", destination, cancellation);
	}

	private static async ValueTask WriteAsync(string content, Stream destination, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		await destination.WriteAsync(_encoding.GetBytes(content), cancellation);
		cancellation.ThrowIfCancellationRequested();
	}

	private static string Millimeters(int value) => (value / 1000m).ToString("0.###", CultureInfo.InvariantCulture) + "mm";

	// 字体来自定义，在带引号的 CSS 字符串中使用码点转义，避免引号或换行结束声明。
	private static string Font(string name)
	{
		if(name == "monospace")
			return name;

		var result = new StringBuilder(name.Length).Append('\'');

		foreach(var symbol in name.EnumerateRunes())
		{
			if(Rune.IsLetterOrDigit(symbol) || symbol.Value is ' ' or '-' or '_')
				result.Append(symbol);
			else
				result.Append('\\').Append(symbol.Value.ToString("x", CultureInfo.InvariantCulture)).Append(' ');
		}

		return result.Append("',monospace").ToString();
	}
	#endregion
}
