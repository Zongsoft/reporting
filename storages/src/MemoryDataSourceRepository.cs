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

using System.Collections.Concurrent;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Storages;

/// <summary>One disposable test catalog per host. No static state or database driver.</summary>
internal sealed class MemoryDataSourceRepository : DataSourceRepositoryBase
{
	private readonly ConcurrentDictionary<(string Workspace, string Source), DataSourceEntry> _entries = new();

	protected override ValueTask InsertAsync(string workspace, DataSourceEntry entry, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		if(!_entries.TryAdd((workspace, entry.SourceId), entry))
			throw new InvalidOperationException(Properties.Resources.DataSource_Duplicate_Message);

		return ValueTask.CompletedTask;
	}

	protected override IAsyncEnumerable<DataSourceEntry> SelectAsync(string workspace, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		return _entries.Where(pair => pair.Key.Workspace == workspace)
			.Select(pair => pair.Value).ToAsyncEnumerable();
	}
}
