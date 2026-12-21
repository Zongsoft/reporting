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

partial class ReportDiagnostic
{
	/// <summary>提供与界面语言无关的报表定义诊断代码。</summary>
	public static class Codes
	{
		/// <summary>提供文件格式的诊断代码。</summary>
		public static class Format
		{
			/// <summary>表示与指定格式不符。</summary>
			public const string Mismatch = "FORMAT_MISMATCH";
			/// <summary>文档编码无效。</summary>
			public const string Encoding = "FORMAT_ENCODING";
			/// <summary>文档语法错误。</summary>
			public const string Syntax = "FORMAT_SYNTAX";
			/// <summary>文档根无效。</summary>
			public const string Root = "FORMAT_ROOT";
			/// <summary>XML 命名空间不符合约定。</summary>
			public const string Namespace = "FORMAT_NAMESPACE";
			/// <summary>缺少版本标记。</summary>
			public const string VersionMissing = "FORMAT_VERSION_MISSING";
			/// <summary>版本标记无效。</summary>
			public const string VersionInvalid = "FORMAT_VERSION_INVALID";
			/// <summary>版本标记冲突。</summary>
			public const string VersionConflict = "FORMAT_VERSION_CONFLICT";
			/// <summary>不支持指定的版本。</summary>
			public const string VersionUnsupported = "FORMAT_VERSION_UNSUPPORTED";
			/// <summary>未知文件成员。</summary>
			public const string Unknown = "FORMAT_UNKNOWN";
			/// <summary>文件成员重复。</summary>
			public const string Duplicate = "FORMAT_DUPLICATE";
			/// <summary>缺少必需成员或必需集合为空。</summary>
			public const string Required = "FORMAT_REQUIRED";
			/// <summary>未选择唯一分支。</summary>
			public const string Choice = "FORMAT_CHOICE";
			/// <summary>子元素顺序错误。</summary>
			public const string Order = "FORMAT_ORDER";
			/// <summary>值的类型或结构不符。</summary>
			public const string Type = "FORMAT_TYPE";
			/// <summary>标量拼写无效。</summary>
			public const string Lexical = "FORMAT_LEXICAL";
			/// <summary>精度无法保留。</summary>
			public const string Precision = "FORMAT_PRECISION";
			/// <summary>数值超出范围。</summary>
			public const string Range = "FORMAT_RANGE";
			/// <summary>字符无法表示。</summary>
			public const string Character = "FORMAT_CHARACTER";
			/// <summary>超出文件或成员限制。</summary>
			public const string Limit = "FORMAT_LIMIT";
			/// <summary>因诊断上限未能完成检查。</summary>
			public const string Incomplete = "FORMAT_INCOMPLETE";
		}

		/// <summary>提供模型构造的诊断代码。</summary>
		public static class Build
		{
			/// <summary>标题无效。</summary>
			public const string Title = "TITLE";
			/// <summary>区域设置无效。</summary>
			public const string Culture = "CULTURE";
			/// <summary>缺少必需声明。</summary>
			public const string Required = "REQUIRED";
			/// <summary>同一作用域中名称重复。</summary>
			public const string Duplicate = "DUPLICATE";
			/// <summary>默认值与参数声明冲突。</summary>
			public const string ParameterDefault = "PARAMETER_DEFAULT";
			/// <summary>字段的精度声明冲突。</summary>
			public const string FieldPrecision = "FIELD_PRECISION";
			/// <summary>页边距超出页面尺寸。</summary>
			public const string PageMargin = "PAGE_MARGIN";
			/// <summary>共享数据集的公开参数未使用。</summary>
			public const string UnusedParameter = "UNUSED_PARAMETER";
		}

		/// <summary>提供离线校验的诊断代码。</summary>
		public static class Validation
		{
			/// <summary>未找到数据源。</summary>
			public const string Source = "SOURCE";
			/// <summary>表或视图不能指定入参。</summary>
			public const string TableArguments = "TABLE_ARGUMENTS";
			/// <summary>未找到报表参数。</summary>
			public const string Parameter = "PARAMETER";
			/// <summary>直接映射的可选参数缺少默认值。</summary>
			public const string OptionalMapping = "OPTIONAL_MAPPING";
			/// <summary>计算输入未按依赖顺序声明。</summary>
			public const string InputOrder = "INPUT_ORDER";
			/// <summary>字段缺失或类型不符。</summary>
			public const string Field = "FIELD";
			/// <summary>字段不支持指定的聚合。</summary>
			public const string Aggregate = "AGGREGATE";
			/// <summary>未找到资源。</summary>
			public const string Resource = "RESOURCE";
			/// <summary>未找到结果。</summary>
			public const string Result = "RESULT";
			/// <summary>区段超出页面可用高度。</summary>
			public const string Page = "PAGE";
			/// <summary>组件边界超出可用空间。</summary>
			public const string Box = "BOX";
			/// <summary>列宽总和超过表格宽度。</summary>
			public const string ColumnWidth = "COLUMN_WIDTH";
		}

		/// <summary>提供执行计划编译的诊断代码。</summary>
		public static class Compilation
		{
			/// <summary>缺少依赖。</summary>
			public const string Missing = "DEPENDENCY_MISSING";
			/// <summary>修订不匹配。</summary>
			public const string Revision = "DEPENDENCY_REVISION";
			/// <summary>契约不匹配。</summary>
			public const string Contract = "DEPENDENCY_CONTRACT";
			/// <summary>表达式语法、名称或函数无效。</summary>
			public const string Expression = "EXPRESSION_INVALID";
			/// <summary>表达式超出当前数据或分页作用域。</summary>
			public const string Scope = "EXPRESSION_SCOPE";
			/// <summary>表达式的操作数或目标类型不匹配。</summary>
			public const string Type = "EXPRESSION_TYPE";
		}

		/// <summary>提供查询绑定的诊断代码。</summary>
		public static class Binding
		{
			/// <summary>未找到数据集。</summary>
			public const string Dataset = "DATASET";
			/// <summary>宿主供数的数据集不适用查询绑定。</summary>
			public const string Supplied = "SUPPLIED";
			/// <summary>未找到目标形参。</summary>
			public const string Target = "TARGET";
			/// <summary>报表参数与目标约束不兼容。</summary>
			public const string Argument = "ARGUMENT";
			/// <summary>必需的目标形参未映射。</summary>
			public const string MissingArgument = "MISSING_ARGUMENT";
			/// <summary>结果结构不匹配。</summary>
			public const string Schema = "SCHEMA";
		}
	}
}
