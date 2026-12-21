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

/// <summary>表示报表定义存在结构错误，无法完成构造。</summary>
public sealed class ReportDefinitionException : Exception
{
	internal ReportDefinitionException(ImmutableArray<ReportDiagnostic> diagnostics) : base(Properties.Resources.Definition_Invalid_Message) =>
		this.Diagnostics = diagnostics;

	/// <summary>获取按声明顺序排列的全部构造诊断。</summary>
	public ImmutableArray<ReportDiagnostic> Diagnostics { get; }
}
