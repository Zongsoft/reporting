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

/// <summary>描述读写、构造、校验或绑定报表定义时发现的问题，路径使用从零开始的模型下标。</summary>
public sealed partial class ReportDiagnostic
{
	#region 构造函数
	private ReportDiagnostic(string code, ReportDiagnosticStage stage, ReportDiagnosticSeverity severity, string path, string message, string? relatedPath = null)
	{
		this.Code = code;
		this.Stage = stage;
		this.Severity = severity;
		this.Path = path;
		this.RelatedPath = relatedPath;
		this.Message = message;
	}
	#endregion

	#region 公共属性
	/// <summary>获取与界面语言无关的诊断代码。</summary>
	public string Code { get; }
	/// <summary>获取发现问题的阶段。</summary>
	public ReportDiagnosticStage Stage { get; }
	/// <summary>获取问题所在的模型路径，空字符串表示文档根。</summary>
	public string Path { get; }
	/// <summary>获取关联声明的路径。查询绑定阶段以 Descriptor 开头的路径指向外部查询描述。</summary>
	public string? RelatedPath { get; }
	/// <summary>获取创建诊断时按界面语言生成的说明。</summary>
	public string Message { get; }
	/// <summary>获取表达式中从零开始的 UTF-16 字符偏移。其他诊断没有偏移。</summary>
	public int? Offset { get; private init; }
	/// <summary>获取问题的严重程度。</summary>
	public ReportDiagnosticSeverity Severity { get; }
	#endregion

	#region 公共方法
	/// <summary>判断指定的诊断集合中是否包含阻止操作成功的错误。</summary>
	/// <param name="diagnostics">已初始化的诊断集合。</param>
	/// <returns>包含错误则返回真，否则返回假。</returns>
	public static bool HasErrors(ImmutableArray<ReportDiagnostic> diagnostics) => GetError(diagnostics) != null;
	#endregion

	#region 内部方法
	internal static ReportDiagnostic? GetError(ImmutableArray<ReportDiagnostic> diagnostics)
	{
		if(diagnostics.IsDefault)
			throw new ArgumentException(Properties.Resources.Definition_DiagnosticsRequired_Message, nameof(diagnostics));

		foreach(var diagnostic in diagnostics)
		{
			if(diagnostic.Severity == ReportDiagnosticSeverity.Error)
				return diagnostic;
		}

		return null;
	}
	#endregion

	#region 重写方法
	public override string ToString() => $"{this.Code} [{this.Path}] {this.Message}";
	#endregion
}

/// <summary>表示报表定义的诊断阶段。</summary>
public enum ReportDiagnosticStage
{
	/// <summary>文档结构及名称检查。</summary>
	Build = 0,
	/// <summary>离线语义检查。</summary>
	Validation = 1,
	/// <summary>查询描述与输入输出契约检查。</summary>
	Binding = 2,
	/// <summary>文件编码、结构、标量表示及文档限制检查。</summary>
	Format = 3,
	/// <summary>固定依赖和执行计划检查。</summary>
	Compilation = 4,
}

/// <summary>表示诊断的严重程度。</summary>
public enum ReportDiagnosticSeverity
{
	/// <summary>警告。</summary>
	Warning = 0,
	/// <summary>错误。</summary>
	Error = 1,
}
