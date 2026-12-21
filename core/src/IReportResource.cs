/*
 *   _____                                ______
 *  /_   /  ____  ____  ____  _________  / __/ /_
 *    / /  / __ \/ __ \/ __ \/ ___/ __ \/ /_/ __/
 *   / /__/ /_/ / / / / /_/ /\_ \/ /_/ / __/ /_
 *  /____/\____/_/ /_/\__  /____/\____/_/  \__/
 *                   /____/
 *
 * Authors:
 *   钟峰(Popeye Zhong) <zongsoft@qq.com>
 *
 * Copyright (c) Zongsoft Studio. All rights reserved.
 *
 * Licensed under the MIT License (see LICENSE).
 */

namespace Zongsoft.Reporting;

public interface IReportResource
{
	/// <summary>获取区分大小写的资源标识，显示名称由 Title 提供。</summary>
	string Name { get; }
	/// <summary>获取不区分大小写的资源类型。</summary>
	string Type { get; }
	string? Title { get; set; }
	string? Extra { get; set; }
	string? Description { get; set; }

	/// <summary>获取按区分大小写的条目名称索引的资源内容。</summary>
	IDictionary<string, ReportResourceEntry> Dictionary { get; }
}
