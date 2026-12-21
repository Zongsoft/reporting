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

using System.Globalization;
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Definitions;

/// <summary>定义文件的标量词法和双向转换规则。</summary>
internal static partial class DefinitionScalar
{
	#region 常量定义
	private const int MAXIMUM_SIZE = 10000000;
	#endregion

	#region 标量规则
	public static Token GetToken(Kind kind) => kind switch
	{
		Kind.Boolean or Kind.True => Token.Boolean,
		Kind.Revision or Kind.ResultIndex or Kind.Precision or Kind.Scale or Kind.Size or Kind.Offset => Token.Number,
		_ => Token.String,
	};

	public static int GetLimit(Kind kind) => kind switch
	{
		Kind.Identifier => DefinitionUtility.MAXIMUM_NAME_LENGTH,
		Kind.Reference => DefinitionUtility.MAXIMUM_REFERENCE_LENGTH,
		Kind.Label or Kind.Culture => DefinitionUtility.MAXIMUM_LABEL_LENGTH,
		_ => DefinitionUtility.MAXIMUM_TEXT_LENGTH,
	};

	public static bool IsValid(Kind kind, int number) => kind switch
	{
		Kind.Boolean => number is 0 or 1,
		Kind.True => number == 1,
		Kind.Revision => number > 0,
		Kind.ResultIndex => number is >= 0 and <= QueryRequest.Command.MAXIMUM_RESULT_INDEX,
		Kind.Precision => number is >= 1 and <= ResultSchema.MAXIMUM_PRECISION,
		Kind.Scale => number is >= 0 and <= ResultSchema.MAXIMUM_PRECISION,
		Kind.Size => number is >= 1 and <= MAXIMUM_SIZE,
		Kind.Offset => number is >= 0 and <= MAXIMUM_SIZE,
		_ => throw new ArgumentOutOfRangeException(nameof(kind)),
	};
	#endregion

	#region 解析方法
	public static bool TryParse(Kind kind, string text, out Value value, out Error error)
	{
		value = default;
		error = Error.None;

		if(GetToken(kind) == Token.Number)
		{
			if(!Unsigned(text))
				return Fail(Error.Lexical, out error);

			if(!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || !IsValid(kind, number))
				return Fail(Error.Range, out error);

			value = new(number);
			return true;
		}

		if(!TryNormalize(kind, text, out var normalized, out error))
			return false;

		switch(kind)
		{
			case Kind.Version:
				var dot = normalized.IndexOf('.');

				if(dot < 1 || !Unsigned(normalized.AsSpan(0, dot)) || !Unsigned(normalized.AsSpan(dot + 1)))
					return Fail(Error.Lexical, out error);

				if(!Version.TryParse(normalized, out var version))
					return Fail(Error.Range, out error);

				value = new(version);
				return true;
			case Kind.Boolean:
			case Kind.True:
				if(normalized != "true" && (kind == Kind.True || normalized != "false"))
					return Fail(Error.Lexical, out error);

				value = new(normalized == "true" ? 1 : 0);
				return true;
			case Kind.FieldType:
			case Kind.FieldRole:
			case Kind.Alignment:
			case Kind.Aggregate:
			case Kind.CalculationAggregate:
			case Kind.ChartKind:
				foreach(var entry in GetTerms(kind))
				{
					if(entry.Text == normalized)
					{
						value = new(entry.Number);
						return true;
					}
				}

				return Fail(Error.Lexical, out error);
			default:
				value = new(normalized);
				return true;
		}
	}

	private static bool Digits(ReadOnlySpan<char> text) => !text.IsEmpty && !text.ContainsAnyExceptInRange('0', '9');
	private static bool Unsigned(ReadOnlySpan<char> text) => Digits(text) && (text.Length == 1 || text[0] != '0');
	private static bool Fail(Error reason, out Error error)
	{
		error = reason;
		return false;
	}
	#endregion

	#region 格式化方法
	public static bool TryFormat(Kind kind, Value value, [NotNullWhen(true)] out string? text, out Error error)
	{
		text = null;
		error = Error.None;

		if(kind == Kind.Version)
		{
			if(value.Reference is not Version { Build: < 0 } version)
				return Fail(Error.Lexical, out error);

			text = version.ToString(2);
			return true;
		}

		if(value.Reference is string source)
			return TryNormalize(kind, source, out text, out error);

		if(GetToken(kind) != Token.String)
		{
			if(!IsValid(kind, value.Number))
				return Fail(Error.Range, out error);

			text = GetToken(kind) == Token.Number ? value.Number.ToString(CultureInfo.InvariantCulture) : value.Number == 0 ? "false" : "true";
			return true;
		}

		foreach(var entry in GetTerms(kind))
		{
			if(entry.Number == value.Number)
			{
				text = entry.Text;
				return true;
			}
		}

		return Fail(Error.Lexical, out error);
	}
	#endregion

	#region 文本检查
	private static bool TryNormalize(Kind kind, string source, [NotNullWhen(true)] out string? result, out Error error)
	{
		result = null;
		error = Error.None;
		var limit = GetLimit(kind);
		var length = 0;
		var normalize = false;

		// 只处理 CR 和 CRLF，保留其他合法空白字符。按规范化后的 UTF-16 长度检查。
		for(int i = 0; i < source.Length; i++)
		{
			char c = source[i];

			if(c == '\r')
			{
				normalize = true;

				if(i + 1 < source.Length && source[i + 1] == '\n')
					i++;
			}
			else if(char.IsSurrogate(c))
			{
				if(!char.IsSurrogatePair(source, i))
					return Fail(Error.Character, out error);

				i++;
				length++;
			}
			else if(c is < ' ' and not ('\t' or '\n') or '\uFFFE' or '\uFFFF')
				return Fail(Error.Character, out error);

			if(++length > limit)
				return Fail(Error.Limit, out error);
		}

		var text = normalize ? string.Create(length, source, CopyText) : source;
		var valid = kind switch
		{
			Kind.Identifier => DefinitionUtility.IsName(text),
			Kind.Reference => DefinitionUtility.IsReference(text),
			Kind.Label => DefinitionUtility.IsLabel(text),
			Kind.Text => DefinitionUtility.IsText(text),
			Kind.Color => DefinitionUtility.IsColor(text),
			Kind.MediaType => ReportDefinition.Resource.IsMediaType(text),
			_ => true,
		};

		if(!valid)
			return Fail(Error.Lexical, out error);

		result = kind == Kind.MediaType ? (text.Equals("image/png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg") : text;
		return true;

		static void CopyText(Span<char> destination, string source)
		{
			int offset = 0;

			for(int i = 0; i < source.Length; i++)
			{
				if(source[i] == '\r')
				{
					destination[offset++] = '\n';

					if(i + 1 < source.Length && source[i + 1] == '\n')
						i++;
				}
				else
					destination[offset++] = source[i];
			}
		}
	}
	#endregion

	#region 固定词表
	private static readonly (string, int)[] _fieldType =
	[
		("string", (int)FieldType.String),
		("int64", (int)FieldType.Int64),
		("decimal", (int)FieldType.Decimal),
		("boolean", (int)FieldType.Boolean),
		("date", (int)FieldType.Date),
		("instant", (int)FieldType.Instant),
	];

	private static readonly (string, int)[] _fieldRole =
	[
		("dimension", (int)FieldRole.Dimension),
		("measure", (int)FieldRole.Measure),
		("detail", (int)FieldRole.Detail),
	];

	private static readonly (string, int)[] _alignment =
	[
		("left", (int)ComponentDefinition.Alignment.Left),
		("center", (int)ComponentDefinition.Alignment.Center),
		("right", (int)ComponentDefinition.Alignment.Right),
	];

	private static readonly (string, int)[] _aggregate =
	[
		("sum", (int)AggregateFunction.Sum),
		("count", (int)AggregateFunction.Count),
		("min", (int)AggregateFunction.Minimum),
		("max", (int)AggregateFunction.Maximum),
		("avg", (int)AggregateFunction.Average),
	];

	private static readonly (string, int)[] _calculationAggregate =
		_aggregate.Where(entry => ReportDefinition.Calculation.Measure.IsAggregate((AggregateFunction)entry.Item2)).ToArray();

	private static readonly (string, int)[] _chartKind =
	[
		("column", (int)ComponentDefinition.ChartKind.Column),
		("bar", (int)ComponentDefinition.ChartKind.Bar),
		("line", (int)ComponentDefinition.ChartKind.Line),
	];

	private static ReadOnlySpan<(string Text, int Number)> GetTerms(Kind kind) => kind switch
	{
		Kind.FieldType => _fieldType,
		Kind.FieldRole => _fieldRole,
		Kind.Alignment => _alignment,
		Kind.Aggregate => _aggregate,
		Kind.ChartKind => _chartKind,
		Kind.CalculationAggregate => _calculationAggregate,
		_ => throw new ArgumentOutOfRangeException(nameof(kind)),
	};
	#endregion

	#region 嵌套类型
	public enum Kind
	{
		Identifier, Reference, Label, Text, Literal, Version, Culture, Color, MediaType,
		Boolean, True, Revision, ResultIndex, Precision, Scale, Size, Offset,
		FieldType, FieldRole, Alignment, Aggregate, CalculationAggregate, ChartKind,
	}

	public enum Token { String, Number, Boolean }
	public enum Error { None, Type, Lexical, Range, Precision, Character, Limit }

	public readonly struct Value
	{
		public Value(int number) => this.Number = number;
		public Value(string text) => this.Reference = text;
		public Value(Version version) => this.Reference = version;
		public object? Reference { get; }
		public int Number { get; }
	}
	#endregion
}
