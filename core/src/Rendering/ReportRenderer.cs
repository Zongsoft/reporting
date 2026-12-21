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

using System.Runtime.CompilerServices;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Rendering;

/// <summary>Dispatches one authorized output without opening a business connection or acquiring jobs.</summary>
public static class ReportRenderer
{
	/// <remarks>Use a temporary destination. Only publish it after the host conditionally commits the current lease.</remarks>
	public static async ValueTask RenderAsync(RenderRequest request, RenderInput input, ReportOutput output, Stream destination,
		Func<RenderInput, CancellationToken, IAsyncEnumerable<ReportPage>>? layout = null,
		CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(input);
		ArgumentNullException.ThrowIfNull(output);
		ArgumentNullException.ThrowIfNull(destination);
		await input.ValidateAsync(request, cancellation);

		if(!destination.CanWrite)
			throw new ArgumentException(Properties.Resources.Output_NotWritable_Message, nameof(destination));
		if(!string.Equals(request.Format, output.Format, StringComparison.OrdinalIgnoreCase))
			throw new NotSupportedException(string.Format(Properties.Resources.Output_FormatUnavailable_Message, request.Format));

		using var consumption = new Consumption(input, cancellation);
		var source = input.WithReader(consumption.Read);
		var writing = output switch
		{
			ReportOutput.Records records => records.WriteAsync(source, destination, cancellation),
			ReportOutput.Pages pages when layout != null => pages.WriteAsync(consumption.Pages(token => layout(source, token)), destination, cancellation),
			ReportOutput.Pages => throw new InvalidOperationException(Properties.Resources.Output_LayoutRequired_Message),
			_ => throw new NotSupportedException(Properties.Resources.Output_Unsupported_Message),
		};

		await writing;
		await input.ValidateAsync(request, cancellation);
		consumption.Verify(output is ReportOutput.Records && !input.Snapshot.Results.IsEmpty);
	}

	#region 完整性核对
	// 跟踪单次分派中请求的每一条序列，最后一行和自然终点是两个不同的事件。
	private sealed class Consumption(RenderInput input, CancellationToken cancellation) : IDisposable
	{
		private readonly Lock _sync = new();
		private int _requested;
		private int _completed;
		private bool _closed;
		private bool _rejected;

		internal IAsyncEnumerable<RecordBatch> Read(string name, CancellationToken token)
		{
			this.Request();
			if(!input.Snapshot.TryGetResult(name, out var result))
				throw Incomplete();

			long remaining = result.RowCount;
			return this.Track(linked => input.ReadResultAsync(name, linked), batch =>
			{
				if(batch == null || batch.Schema != result.Schema || batch.Rows.Length > remaining)
					throw Incomplete();

				remaining -= batch.Rows.Length;
			}, () => remaining == 0, token);
		}

		internal IAsyncEnumerable<ReportPage> Pages(Func<CancellationToken, IAsyncEnumerable<ReportPage>> layout)
		{
			this.Request();
			int count = 0;
			return this.Track(layout, page =>
			{
				if(page == null || page.Number != checked(++count))
					throw Incomplete();
			}, () => count > 0, cancellation);
		}

		private void Request()
		{
			lock(_sync)
			{
				if(_closed)
					throw Incomplete();

				_requested = checked(_requested + 1);
			}
		}

		private IAsyncEnumerable<T> Track<T>(Func<CancellationToken, IAsyncEnumerable<T>> open, Action<T> check,
			Func<bool> complete, CancellationToken token)
		{
			int started = 0;
			return ReadAsync(token);

			async IAsyncEnumerable<T> ReadAsync([EnumeratorCancellation] CancellationToken current)
			{
				lock(_sync)
				{
					if(_closed || started != 0)
					{
						_rejected = true;
						throw Incomplete();
					}

					started++;
				}

				using var linked = current == cancellation ? null : CancellationTokenSource.CreateLinkedTokenSource(current, cancellation);
				var active = linked?.Token ?? cancellation;
				active.ThrowIfCancellationRequested();

				await foreach(var item in open(active).WithCancellation(active))
				{
					active.ThrowIfCancellationRequested();
					check(item);
					yield return item;
				}

				active.ThrowIfCancellationRequested();
				if(!complete())
					throw Incomplete();

				lock(_sync)
					_completed++;
			}
		}

		internal void Verify(bool requireResult)
		{
			lock(_sync)
			{
				_closed = true;
				if(_rejected || _requested != _completed || requireResult && _completed == 0)
					throw Incomplete();
			}
		}

		private static InvalidDataException Incomplete() => new(Properties.Resources.Output_Incomplete_Message);

		public void Dispose()
		{
			lock(_sync)
				_closed = true;
		}
	}
	#endregion
}
