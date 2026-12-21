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

/// <summary>数据源的目录条目，不包含连接信息和凭据。</summary>
public sealed class DataSourceEntry
{
	public string SourceId { get; init; } = string.Empty;
	public string Driver { get; init; } = string.Empty;
}

/// <summary>对已授权工作区内的数据源目录执行操作。</summary>
public interface IDataSourceRepository
{
	ValueTask AddAsync(Guid workspaceId, DataSourceEntry entry, CancellationToken cancellation = default);
	IAsyncEnumerable<DataSourceEntry> ListAsync(Guid workspaceId, CancellationToken cancellation = default);
}

public abstract class DataSourceRepositoryBase : IDataSourceRepository
{
	public ValueTask AddAsync(Guid workspaceId, DataSourceEntry entry, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(entry);
		ArgumentException.ThrowIfNullOrWhiteSpace(entry.SourceId);
		ArgumentException.ThrowIfNullOrWhiteSpace(entry.Driver);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(entry.SourceId.Length, 128);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(entry.Driver.Length, 64);
		cancellation.ThrowIfCancellationRequested();
		return this.InsertAsync(Workspace(workspaceId), entry, cancellation);
	}

	public IAsyncEnumerable<DataSourceEntry> ListAsync(Guid workspaceId, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		return this.SelectAsync(Workspace(workspaceId), cancellation);
	}

	private static string Workspace(Guid id) => id == Guid.Empty ?
		throw new ArgumentException(Properties.Resources.Workspace_Required_Message, nameof(id)) : id.ToString("N");

	protected abstract ValueTask InsertAsync(string workspace, DataSourceEntry entry, CancellationToken cancellation);
	protected abstract IAsyncEnumerable<DataSourceEntry> SelectAsync(string workspace, CancellationToken cancellation);
}
