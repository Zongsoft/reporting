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

namespace Zongsoft.Reporting.Definitions;

/// <summary>表示共享数据集定义存在声明冲突，无法完成构造。</summary>
public sealed class SharedDatasetDefinitionException : Exception
{
	internal SharedDatasetDefinitionException(ImmutableArray<ReportDiagnostic> diagnostics) : base(Properties.Resources.SharedDataset_Invalid_Message) =>
		this.Diagnostics = diagnostics;

	/// <summary>获取本次构造发现的全部诊断。</summary>
	public ImmutableArray<ReportDiagnostic> Diagnostics { get; }
}
