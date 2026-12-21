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

namespace Zongsoft.Reporting.Definitions;

/// <summary>指定如何汇总一组字段值。</summary>
public enum AggregateFunction
{
	/// <summary>求和。</summary>
	Sum,
	/// <summary>计数。</summary>
	Count,
	/// <summary>最小值。</summary>
	Minimum,
	/// <summary>最大值。</summary>
	Maximum,
	/// <summary>平均值。</summary>
	Average,
}
