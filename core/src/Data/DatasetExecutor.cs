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

namespace Zongsoft.Reporting.Data;

internal static partial class DatasetExecutor
{
	/// <summary>接管写入器并主动消费来源。先成功关闭来源，再核对完成信息并封存正文。</summary>
	internal static ValueTask ExecuteAsync(Func<CancellationToken, ValueTask<DatasetReader>> openAsync, Writer writer, CancellationToken cancellation) =>
		ExecuteAsync(openAsync, writer, null, cancellation);

	internal static async ValueTask ExecuteAsync(Func<CancellationToken, ValueTask<DatasetReader>> openAsync, Writer writer,
		Action? verify, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(writer);
		Exception? failure = null;

		try
		{
			ArgumentNullException.ThrowIfNull(openAsync);
			cancellation.ThrowIfCancellationRequested();
			var reader = await openAsync(cancellation) ?? throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);

			try
			{
				cancellation.ThrowIfCancellationRequested();

				if(reader.Schema != writer.Schema)
					throw new InvalidDataException(string.Format(Properties.Resources.Dataset_SchemaMismatch_Message, writer.Name));

				// 枚举器和读取器共用同一关闭路径。写入失败时先结束来源的借用，再释放写入端。
				var iterator = reader.ReadAsync(cancellation).GetAsyncEnumerator(cancellation);

				while(await iterator.MoveNextAsync())
					await writer.AppendAsync(iterator.Current, cancellation);

				await iterator.DisposeAsync();
			}
			catch(Exception error)
			{
				failure = error;
				throw;
			}
			finally
			{
				await DisposeAsync(reader, failure);
			}

			cancellation.ThrowIfCancellationRequested();

			if(!reader.TryGetCompletion(out var completion))
				throw new InvalidDataException(Properties.Resources.Dataset_Incomplete_Message);

			verify?.Invoke();
			await writer.SealAsync(completion, cancellation);
		}
		catch(Exception error)
		{
			failure = error;
			throw;
		}
		finally
		{
			await DisposeAsync(writer, failure);
		}
	}

	internal static async ValueTask DisposeAsync(IAsyncDisposable resource, Exception? failure)
	{
		try
		{
			await resource.DisposeAsync();
		}
		catch(Exception error) when(failure != null)
		{
			if(!ReferenceEquals(error, failure))
				failure.Data[resource.GetType()] = error;
		}
	}
}
