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

using System.Buffers;
using System.Text.Unicode;
using System.Globalization;

namespace Zongsoft.Reporting.Rendering.Csv;

/// <summary>从已授权快照中逐批导出一份命名结果，使用不带字节序标记的 UTF-8 和 CRLF 行尾。</summary>
public static class CsvExporter
{
	#region 公共方法
	/// <summary>创建以字段名为表头的记录输出。空值写成空字段，空字符串写成一对双引号。</summary>
	/// <param name="resultName">区分大小写的结果名称。</param>
	/// <remarks>保留文本原值，包括前导零和公式前缀。电子表格导入方应按文本类型读取字符串列。</remarks>
	public static ReportOutput.Records Create(string resultName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(resultName);
		return new("csv", (input, destination, cancellation) => WriteAsync(resultName, input, destination, cancellation));
	}
	#endregion

	#region 私有方法
	private static async ValueTask WriteAsync(string name, RenderInput input, Stream destination, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(input);
		ArgumentNullException.ThrowIfNull(destination);
		cancellation.ThrowIfCancellationRequested();

		if(!input.Snapshot.TryGetResult(name, out var result))
			throw new KeyNotFoundException(Properties.Resources.Result_Missing_Message);

		var writer = new Writer(destination, cancellation);
		var fields = result.Schema.Fields;

		for(int i = 0; i < fields.Length; i++)
		{
			if(i > 0)
				await writer.WriteAsync(",");

			await writer.WriteAsync(fields[i].Name);
		}

		await writer.WriteAsync("\r\n");
		long remaining = result.RowCount;

		// 即使已收到清单声明的全部行，也要推进至自然终点，确认末批之后没有读取故障。
		await foreach(var batch in input.ReadResultAsync(name, cancellation).WithCancellation(cancellation))
		{
			cancellation.ThrowIfCancellationRequested();
			if(batch == null || batch.Schema != result.Schema || batch.Rows.Length > remaining)
				throw new InvalidDataException(Properties.Resources.Result_Mismatch_Message);

			foreach(var row in batch.Rows)
			{
				cancellation.ThrowIfCancellationRequested();

				for(int i = 0; i < row.Length; i++)
				{
					if(i > 0)
						await writer.WriteAsync(",");

					if(row[i] is string text)
						await writer.WriteTextAsync(text);
					else if(row[i] is { } value)
						await writer.WriteAsync(Format(value));
				}

				await writer.WriteAsync("\r\n");
			}

			remaining -= batch.Rows.Length;
			await writer.FlushAsync();
		}

		cancellation.ThrowIfCancellationRequested();
		if(remaining != 0)
			throw new InvalidDataException(Properties.Resources.Result_Mismatch_Message);

		await writer.FlushAsync();
	}

	private static string Format(object value) => value switch
	{
		long integer => integer.ToString(CultureInfo.InvariantCulture),
		decimal number => number.ToString(CultureInfo.InvariantCulture),
		bool boolean => boolean ? "true" : "false",
		DateOnly date => date.ToString("O", CultureInfo.InvariantCulture),
		DateTimeOffset instant => instant.ToString("O", CultureInfo.InvariantCulture),
		_ => throw new InvalidDataException(Properties.Resources.Result_Unsupported_Message),
	};
	#endregion

	#region 嵌套类型
	// 固定大小的缓冲只在正常路径写出，失败或取消时不再向借用的流补写。
	private sealed class Writer(Stream destination, CancellationToken cancellation)
	{
		private readonly byte[] _buffer = new byte[8192];
		private int _length;

		internal async ValueTask WriteTextAsync(string text)
		{
			if(text.Length != 0 && !text.AsSpan().ContainsAny(",\"\r\n"))
			{
				await this.WriteAsync(text);
				return;
			}

			await this.WriteAsync("\"");
			int start = 0, end;

			while((end = text.IndexOf('"', start)) >= 0)
			{
				await this.WriteAsync(text.AsMemory(start, end - start + 1));
				await this.WriteAsync("\"");
				start = end + 1;
			}

			await this.WriteAsync(text.AsMemory(start));
			await this.WriteAsync("\"");
		}

		internal ValueTask WriteAsync(string text) => this.WriteAsync(text.AsMemory());

		private async ValueTask WriteAsync(ReadOnlyMemory<char> text)
		{
			while(!text.IsEmpty)
			{
				cancellation.ThrowIfCancellationRequested();
				var status = Utf8.FromUtf16(text.Span, _buffer.AsSpan(_length), out int consumed, out int written, replaceInvalidSequences: false);
				_length += written;

				if(status == OperationStatus.Done)
					return;
				if(status != OperationStatus.DestinationTooSmall)
					throw new InvalidDataException(Properties.Resources.Result_Unsupported_Message);

				text = text[consumed..];
				await this.FlushAsync();
			}
		}

		internal async ValueTask FlushAsync()
		{
			if(_length == 0)
				return;

			cancellation.ThrowIfCancellationRequested();
			await destination.WriteAsync(_buffer.AsMemory(0, _length), cancellation);
			cancellation.ThrowIfCancellationRequested();
			_length = 0;
		}
	}
	#endregion
}
