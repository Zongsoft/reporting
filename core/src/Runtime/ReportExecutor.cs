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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Runtime;

/// <summary>执行已经过宿主授权的报表。结果仅在所有来源和计算成功关闭后交付。</summary>
public static partial class ReportExecutor
{
	#region 执行方法
	/// <summary>执行报表，将本次结果保留在内存中供重复读取。</summary>
	public static ValueTask<Result> ExecuteAsync(ReportDefinition definition, Input input, CancellationToken cancellation = default) =>
		ExecuteAsync(ReportCompiler.Embed(definition, input, cancellation), input, cancellation);

	/// <summary>按只读计划执行，内存结果由本次调用独占。</summary>
	public static async ValueTask<Result> ExecuteAsync(ReportPlan plan, Input input, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		using var context = new Context(plan, input);
		await context.PrepareAsync(cancellation);
		var storage = new MemoryStore(context);
		await context.ExecuteAsync(storage, cancellation);
		var result = storage.Complete();
		cancellation.ThrowIfCancellationRequested();
		return result;
	}

	/// <summary>在指定的私有候选中执行报表。物理封存成功后允许本次调用重读，运行仓储另行决定业务可见性。</summary>
	public static ValueTask<Result> ExecuteAsync(ReportDefinition definition, Input input, ISnapshotStore store,
		ISnapshotStore.Key key, string reportId, int revision, CancellationToken cancellation = default) =>
		ExecuteAsync(ReportCompiler.Embed(definition, input, cancellation), input, store, key, reportId, revision, cancellation);

	/// <summary>预检本次输入，按只读计划写入指定快照候选。</summary>
	public static async ValueTask<Result> ExecuteAsync(ReportPlan plan, Input input, ISnapshotStore store,
		ISnapshotStore.Key key, string reportId, int revision, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(store);
		ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(revision);
		key.Validate();
		cancellation.ThrowIfCancellationRequested();
		using var context = new Context(plan, input);
		await context.PrepareAsync(cancellation);
		var storage = await SnapshotWriter.CreateAsync(context, store, key, reportId, revision, cancellation);
		Exception? failure = null;

		try
		{
			await context.ExecuteAsync(storage, cancellation);
			return await storage.SealAsync(reportId, revision, cancellation);
		}
		catch(Exception error)
		{
			failure = error;
			throw;
		}
		finally
		{
			await DatasetExecutor.DisposeAsync(storage, failure);
		}
	}
	#endregion

	#region 存储契约
	internal interface IStorage
	{
		DatasetExecutor.Writer CreateWriter(int ordinal);
		IAsyncEnumerable<RecordBatch> ReadAsync(int ordinal, CancellationToken cancellation = default);
	}
	#endregion

	#region 执行结果
	/// <summary>一次已完成的执行结果。按名称重复读取不会再次打开业务来源。</summary>
	public sealed class Result : IAsyncDisposable
	{
		private readonly Dictionary<string, int> _positions;
		private Func<int, CancellationToken, IAsyncEnumerable<RecordBatch>>? _read;

		internal Result(ImmutableArray<SnapshotResult> results, Func<int, CancellationToken, IAsyncEnumerable<RecordBatch>> read,
			SnapshotManifest? snapshot = null, ReadOnlyMemory<byte> content = default)
		{
			this.Results = results;
			this.Snapshot = snapshot;
			this.Content = content;
			_read = read;
			_positions = new(results.Length, StringComparer.Ordinal);

			for(int i = 0; i < results.Length; i++)
				_positions.Add(results[i].Name, i);
		}

		/// <summary>获取按报表声明顺序排列的逻辑结果。</summary>
		public ImmutableArray<SnapshotResult> Results { get; }
		/// <summary>获取文件执行产生的逻辑清单。内存执行时为空。</summary>
		public SnapshotManifest? Snapshot { get; }
		internal ReadOnlyMemory<byte> Content { get; private set; }

		/// <summary>读取指定逻辑结果。每次枚举有独立的消费位置。</summary>
		public async IAsyncEnumerable<RecordBatch> ReadAsync(string name, [EnumeratorCancellation] CancellationToken cancellation = default)
		{
			cancellation.ThrowIfCancellationRequested();
			var read = Volatile.Read(ref _read);
			ObjectDisposedException.ThrowIf(read == null, this);

			await foreach(var batch in read(_positions[name], cancellation).WithCancellation(cancellation))
			{
				cancellation.ThrowIfCancellationRequested();
				yield return batch;
			}
		}

		/// <summary>停止接纳新读取。已经开始的读取保留本次借用。</summary>
		public ValueTask DisposeAsync()
		{
			Interlocked.Exchange(ref _read, null);
			this.Content = default;
			return default;
		}
	}
	#endregion
}
