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
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Expressions;

/// <summary>表示一个已完成类型和作用域检查的只读属性公式。</summary>
public sealed partial class ReportExpression
{
	#region 私有变量
	private readonly ReportDefinition _definition;
	private readonly Node _root;
	private readonly string? _resultName;
	#endregion

	#region 构造函数
	private ReportExpression(ReportDefinition definition, Scope scope, string? resultName, Node root, ImmutableArray<string> results)
	{
		_definition = definition;
		_resultName = resultName;
		_root = root;
		this.EvaluationScope = scope;
		this.ResultNames = results;
	}
	#endregion

	#region 公共属性
	/// <summary>获取求值作用域。</summary>
	public Scope EvaluationScope { get; }
	/// <summary>获取公式引用的命名结果。</summary>
	public ImmutableArray<string> ResultNames { get; }
	#endregion

	#region 公共方法
	/// <summary>按照与报表编译相同的规则检查并绑定设计期公式。</summary>
	/// <param name="definition">当前冻结的报表定义。</param>
	/// <param name="language">表达式语言，当前为 fx-v1。</param>
	/// <param name="text">公式原文。</param>
	/// <param name="type">目标属性类型。</param>
	/// <param name="scope">允许引用的上下文。</param>
	/// <param name="resultName">行或分组所属的结果，其他作用域为空。</param>
	/// <param name="expression">成功时返回已绑定公式。</param>
	/// <param name="diagnostic">失败时返回首个错误及字符偏移。</param>
	/// <returns>绑定成功则返回真。</returns>
	public static bool TryCompile(ReportDefinition definition, string language, string text, FieldType type, Scope scope, string? resultName,
		[NotNullWhen(true)] out ReportExpression? expression, [NotNullWhen(false)] out ReportDiagnostic? diagnostic) =>
		TryCompile(definition, language, text, type, scope, resultName, "Formula", out expression, out diagnostic);

	public override string ToString() => $"{this.EvaluationScope} ({_root.Type})";
	#endregion

	#region 内部方法
	internal static bool TryCompile(ReportDefinition definition, string language, string text, FieldType type, Scope scope, string? resultName,
		string path, [NotNullWhen(true)] out ReportExpression? expression, [NotNullWhen(false)] out ReportDiagnostic? diagnostic)
	{
		ArgumentNullException.ThrowIfNull(definition);
		expression = null;

		if(language != "fx-v1")
		{
			diagnostic = ReportDiagnostic.Factory.Expression(path + ".Language", ReportDiagnostic.Codes.Compilation.Expression, 0);
			return false;
		}

		path += ".Text";
		if(!Enum.IsDefined(scope) || (scope is Scope.Row or Scope.Group ? resultName == null || !definition.TryGetResultSchema(resultName, out _) : resultName != null))
		{
			diagnostic = ReportDiagnostic.Factory.Expression(path, ReportDiagnostic.Codes.Compilation.Scope, 0);
			return false;
		}

		try
		{
			var binder = new Binder(definition, scope, resultName);
			var syntax = Parse(text);
			var root = binder.Bind(syntax);

			if(!Enum.IsDefined(type) || root.Type != type && (root.Type != null || type != FieldType.String))
				throw new BindingException(syntax.Offset, ReportDiagnostic.Codes.Compilation.Type);

			expression = new(definition, scope, resultName, root, [.. binder.Results]);
			diagnostic = null;
			return true;
		}
		catch(FormatException error) when(error.Data["Offset"] is int offset)
		{
			diagnostic = ReportDiagnostic.Factory.Expression(path, ReportDiagnostic.Codes.Compilation.Expression, offset);
			return false;
		}
		catch(BindingException error)
		{
			diagnostic = ReportDiagnostic.Factory.Expression(path, error.Code, error.Offset);
			return false;
		}
	}
	#endregion

	#region 嵌套类型
	/// <summary>限定属性能够访问的数据和分页信息。</summary>
	public enum Scope
	{
		/// <summary>报表参数、报表内置值及命名结果聚合。</summary>
		Report,
		/// <summary>已确定页码与总页数的页头或页尾。</summary>
		Page,
		/// <summary>指定结果的当前明细行。</summary>
		Row,
		/// <summary>指定结果的当前分组。</summary>
		Group,
	}

	private sealed class BindingException(int offset, string code) : Exception
	{
		public int Offset { get; } = offset;
		public string Code { get; } = code;
	}

	private sealed class Node(Operation operation, FieldType? type, object? value = null, int index = -1, ImmutableArray<Node> arguments = default)
	{
		internal Operation Operation { get; } = operation;
		internal FieldType? Type { get; } = type;
		internal object? Value { get; } = value;
		internal int Index { get; } = index;
		internal ImmutableArray<Node> Arguments { get; } = arguments;
	}

	private enum Operation
	{
		Literal, Parameter, Global, Field, Result, Concat, Format, If, Coalesce, IsNull, Equal, GreaterThan,
		Add, Subtract, Multiply, Divide, Count, Sum, Avg, Min, Max,
	}
	#endregion
}
