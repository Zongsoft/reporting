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

using Zongsoft.Data;
using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Storages;

internal sealed class DataSourceRepository(IDataAccessor accessor) : DataSourceRepositoryBase
{
	private const string ENTITY = "Reporting.DataSource";

	protected override async ValueTask InsertAsync(string workspace, DataSourceEntry entry, CancellationToken cancellation)
	{
		await accessor.InsertAsync(ENTITY, new { WorkspaceId = workspace, entry.SourceId, entry.Driver }, cancellation);
	}

	protected override IAsyncEnumerable<DataSourceEntry> SelectAsync(string workspace, CancellationToken cancellation) =>
		accessor.SelectAsync<DataSourceEntry>(ENTITY, Condition.Equal("WorkspaceId", workspace), "SourceId,Driver", cancellation);
}
