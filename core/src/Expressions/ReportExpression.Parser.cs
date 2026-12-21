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

using System.Text;
using System.Collections.Immutable;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Expressions;

partial class ReportExpression
{
	#region 语法解析
	internal static Syntax Parse(string text) => new Parser(text).Parse();

	#endregion

	#region 嵌套类型
	/// <summary>属性公式的语法节点。偏移是原文从零开始的 UTF-16 位置。</summary>
	internal sealed class Syntax
	{
		internal Syntax(int offset, object? value)
		{
			this.Offset = offset;
			this.Value = value;
			this.Arguments = [];
		}

		internal Syntax(int offset, string name, ImmutableArray<Syntax> arguments)
		{
			this.Offset = offset;
			this.Name = name;
			this.IsCall = !arguments.IsDefault;
			this.Arguments = arguments.IsDefault ? [] : arguments;
		}

		internal int Offset { get; }
		internal string? Name { get; }
		internal object? Value { get; }
		internal bool IsCall { get; }
		internal ImmutableArray<Syntax> Arguments { get; }
	}

	private sealed class Parser(string text)
	{
		#region 常量定义
		private const int MAXIMUM_LENGTH = 4096;
		private const int MAXIMUM_DEPTH = 32;
		private const int MAXIMUM_NODES = 256;
		#endregion

		#region 私有变量
		private int _offset;
		private int _count;
		#endregion

		#region 解析方法
		internal Syntax Parse()
		{
			if(string.IsNullOrEmpty(text))
				throw Invalid(0);
			if(text.Length > MAXIMUM_LENGTH)
				throw Invalid(MAXIMUM_LENGTH);

			var result = this.Read(1);
			this.SkipWhitespace();
			return _offset == text.Length ? result : throw Invalid(_offset);
		}

		private Syntax Read(int depth)
		{
			this.SkipWhitespace();
			if(depth > MAXIMUM_DEPTH || ++_count > MAXIMUM_NODES)
				throw Invalid(_offset);

			int start = _offset;
			if(this.Current == '"')
				return new(start, this.ReadString());
			if(this.Current == '-' || char.IsAsciiDigit(this.Current))
				return new(start, this.ReadNumber());

			this.ReadIdentifier();

			switch(text.AsSpan(start, _offset - start))
			{
				case "true":
					return new(start, true);
				case "false":
					return new(start, false);
				case "null":
					return new(start, null);
			}

			while(this.Take('.'))
				this.ReadIdentifier();

			var name = text[start.._offset];
			this.SkipWhitespace();

			if(!this.Take('('))
				return new(start, name, default);

			this.SkipWhitespace();
			if(this.Take(')'))
				return new(start, name, []);

			var arguments = ImmutableArray.CreateBuilder<Syntax>();

			do
			{
				arguments.Add(this.Read(depth + 1));
				this.SkipWhitespace();
			}
			while(this.Take(','));

			if(!this.Take(')'))
				throw Invalid(_offset);

			return new(start, name, arguments.DrainToImmutable());
		}

		private void ReadIdentifier()
		{
			if(!char.IsAsciiLetter(this.Current) && this.Current != '_')
				throw Invalid(_offset);

			int start = _offset++;
			while(char.IsAsciiLetterOrDigit(this.Current) || this.Current is '_' or '-')
			{
				if(_offset - start >= DefinitionUtility.MAXIMUM_NAME_LENGTH)
					throw Invalid(_offset);

				_offset++;
			}
		}
		#endregion

		#region 数字解析
		private object ReadNumber()
		{
			int start = _offset;
			this.Take('-');

			if(!this.Take('0'))
				this.ReadDigits();

			var type = this.Take('.') ? FieldType.Decimal : FieldType.Int64;
			if(type == FieldType.Decimal)
				this.ReadDigits();

			// 与定义中的标量共用整数范围、小数精度和舍入检查。
			return DefinitionScalar.TryParseLiteral(type, text[start.._offset], out var value, out _) ? value : throw Invalid(start);
		}

		private void ReadDigits()
		{
			if(!char.IsAsciiDigit(this.Current))
				throw Invalid(_offset);

			do
			{
				_offset++;
			}
			while(char.IsAsciiDigit(this.Current));
		}
		#endregion

		#region 字符串解析
		private string ReadString()
		{
			_offset++;
			var result = new StringBuilder();

			while(!this.Take('"'))
			{
				int start = _offset;
				char character = this.ReadCharacter();

				if(char.IsLowSurrogate(character))
					throw Invalid(start);

				result.Append(character);
				if(char.IsHighSurrogate(character))
				{
					char low = this.ReadCharacter();
					if(!char.IsLowSurrogate(low))
						throw Invalid(start);

					result.Append(low);
				}
			}

			return result.ToString();
		}

		private char ReadCharacter()
		{
			if(this.Current < ' ')
				throw Invalid(_offset);
			if(!this.Take('\\'))
				return text[_offset++];
			if(_offset == text.Length)
				throw Invalid(_offset);

			return text[_offset++] switch
			{
				'"' => '"',
				'\\' => '\\',
				'/' => '/',
				'b' => '\b',
				'f' => '\f',
				'n' => '\n',
				'r' => '\r',
				't' => '\t',
				'u' => this.ReadUnicode(),
				_ => throw Invalid(_offset - 1),
			};
		}

		private char ReadUnicode()
		{
			int code = 0;

			for(int i = 0; i < 4; i++)
			{
				char digit = this.Current;
				if(!char.IsAsciiHexDigit(digit))
					throw Invalid(_offset);

				code = code * 16 + (char.IsAsciiDigit(digit) ? digit - '0' : char.ToUpperInvariant(digit) - 'A' + 10);
				_offset++;
			}

			return (char)code;
		}
		#endregion

		#region 辅助方法
		private char Current => _offset < text.Length ? text[_offset] : '\0';

		private bool Take(char character)
		{
			if(this.Current != character)
				return false;

			_offset++;
			return true;
		}

		private void SkipWhitespace()
		{
			while(char.IsWhiteSpace(this.Current))
				_offset++;
		}

		private static FormatException Invalid(int offset)
		{
			var error = new FormatException(Properties.Resources.Expression_Syntax_Message);
			error.Data["Offset"] = offset;
			return error;
		}
		#endregion
	}
	#endregion
}
