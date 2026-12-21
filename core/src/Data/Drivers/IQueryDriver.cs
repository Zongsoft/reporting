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

namespace Zongsoft.Reporting.Data.Drivers;

/// <summary>按宿主核准的固定映射打开一次查询。</summary>
public interface IQueryDriver
{
	/// <summary>获取驱动的精确名称。</summary>
	string Name { get; }

	/// <summary>检查批准项、结构和本次输入，不得打开业务来源。</summary>
	void Validate(QueryContext context);

	/// <summary>为通过预检和授权复核的调用创建独立读取器。</summary>
	ValueTask<DatasetReader> OpenAsync(QueryContext context, DatasetReader.Limits limits, CancellationToken cancellation = default);
}
