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

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Runtime.Snapshots;

partial class SnapshotWriter
{
	#region 私有变量
	private readonly ReportExecutor.Context? _context;
	private readonly List<SnapshotManifest.Index.Body>? _bodies;
	private readonly SnapshotReader? _reader;
	private readonly ISnapshotStore.Key _key;
	private int _disposed;
	#endregion

	#region 构造函数
	private SnapshotWriter(ReportExecutor.Context context, ISnapshotStore.IWriter writer, SnapshotReader reader, ISnapshotStore.Key key) :
		this(writer, context.Budget, context.Input.Compression, context.Input.Limits.RawBytes, context.Input.Limits.StoredBytes)
	{
		_context = context;
		_key = key;
		_reader = reader;
		_bodies = new(context.BodyCount);
	}

	internal static async ValueTask<SnapshotWriter> CreateAsync(ReportExecutor.Context context,
		ISnapshotStore store, ISnapshotStore.Key key, string reportId, int revision, CancellationToken cancellation)
	{
		if(context.Results.Length > SnapshotManifest.Index.MAXIMUM_RESULTS ||
			context.Results.Any(result => result.Schema.Fields.Length > SnapshotCodec.MAXIMUM_COLUMNS))
			throw new InvalidDataException(Properties.Resources.Snapshot_LimitExceeded_Message);

		ValidateCompression(context.Input.Compression);
		var reader = new SnapshotReader(store, key, context.Budget);
		// 先编码零行清单，拒绝已知的非法文本或超限元数据，禁止留下候选。
		var empty = new List<SnapshotManifest.Index.Body>(context.BodyCount);

		foreach(var result in context.Results)
		{
			cancellation.ThrowIfCancellationRequested();
			if(result.Body == empty.Count)
				empty.Add(new(new SnapshotCodec(result.Schema), 0, []));
		}

		CreateIndex(context, key, reportId, revision, empty).Encode();
		cancellation.ThrowIfCancellationRequested();
		var writer = await store.CreateAsync(key, cancellation);

		try
		{
			cancellation.ThrowIfCancellationRequested();
			return new SnapshotWriter(context, writer, reader, key);
		}
		catch(Exception error)
		{
			await DatasetExecutor.DisposeAsync(writer, error);
			throw;
		}
	}
	#endregion

	#region 存储方法
	DatasetExecutor.Writer ReportExecutor.IStorage.CreateWriter(int ordinal)
	{
		_context!.CheckProducer(ordinal, _bodies!.Count);
		var result = _context.Results[ordinal];
		var limits = _context.Input.Limits;
		return this.CreateWriter(result.Schema, result.Name, _context.RowLimit, limits.MaxBatches);
	}

	IAsyncEnumerable<RecordBatch> ReportExecutor.IStorage.ReadAsync(int ordinal, CancellationToken cancellation)
	{
		int position = _context!.Results[ordinal].Body;

		if(position >= _bodies!.Count || Volatile.Read(ref _state) < 0)
			throw new InvalidOperationException(Properties.Resources.Execution_Unavailable_Message);

		return _reader!.ReadAsync(_bodies[position], _context.Input.Limits, true, cancellation);
	}

	internal async ValueTask<ReportExecutor.Result> SealAsync(string reportId, int revision, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		if(_bodies!.Count != _context!.BodyCount || Interlocked.CompareExchange(ref _state, -1, 0) != 0)
			throw new InvalidOperationException(Properties.Resources.Snapshot_WriterUnavailable_Message);

		var index = CreateIndex(_context, _key, reportId, revision, _bodies);
		var content = index.Encode();

		// 物理封存和关闭必须全部成功。此时尚未在运行仓储登记可见性。
		await _writer.SealAsync(cancellation);
		await this.DisposeAsync();
		cancellation.ThrowIfCancellationRequested();
		var limits = _context.Input.Limits;
		var reader = _reader!;
		cancellation.ThrowIfCancellationRequested();

		return new ReportExecutor.Result(index.Manifest.Results,
			(ordinal, token) => reader.ReadAsync(index.Resolve(ordinal), limits, false, token), index.Manifest, content);
	}

	private static SnapshotManifest.Index CreateIndex(ReportExecutor.Context context, ISnapshotStore.Key key,
		string reportId, int revision, List<SnapshotManifest.Index.Body> bodies)
	{
		var plan = context.Results;
		var links = new (string Name, int Body)[plan.Length];

		for(int i = 0; i < links.Length; i++)
			links[i] = (plan[i].Name, plan[i].Body);

		var index = new SnapshotManifest.Index(key, reportId, revision, links, [.. bodies]);
		index.Validate(plan.AsSpan());
		return index;
	}
	#endregion

	#region 资源释放
	public ValueTask DisposeAsync()
	{
		if(Interlocked.Exchange(ref _disposed, 1) != 0)
			return default;

		Volatile.Write(ref _state, -1);
		return _writer.DisposeAsync();
	}
	#endregion
}
