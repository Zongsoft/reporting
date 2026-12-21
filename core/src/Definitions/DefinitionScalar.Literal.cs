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

partial class DefinitionScalar
{
	#region 默认值
	public static bool TryParseLiteral(FieldType type, string text, [NotNullWhen(true)] out object? value, out Error error)
	{
		value = null;
		error = Error.None;

		switch(type)
		{
			case FieldType.String:
				value = text;
				return true;
			case FieldType.Boolean:
				if(text is not ("true" or "false"))
					return Fail(Error.Lexical, out error);

				value = text == "true";
				return true;
			case FieldType.Int64:
				if(!Unsigned(Magnitude(text)))
					return Fail(Error.Lexical, out error);

				if(!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
					return Fail(Error.Range, out error);

				value = integer;
				return true;
			case FieldType.Decimal:
				if(!CheckDecimal(text, out var scale, out error))
					return false;

				if(!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) || number.Scale != scale)
					return Fail(Error.Precision, out error);

				value = number;
				return true;
			case FieldType.Date:
				if(!Matches(text, "####-##-##"))
					return Fail(Error.Lexical, out error);

				if(!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
					return Fail(Error.Range, out error);

				value = date;
				return true;
			case FieldType.Instant:
				if(!TryParseInstant(text, out var instant, out error))
					return false;

				value = instant;
				return true;
			default:
				return Fail(Error.Type, out error);
		}
	}

	public static bool TryFormatLiteral(FieldType type, object value, [NotNullWhen(true)] out string? text, out Error error)
	{
		error = Error.None;
		text = null;

		if(!ScalarValue.Matches(type, value))
			return Fail(Error.Type, out error);

		switch(value)
		{
			case string literal:
				text = literal;
				break;
			case bool flag:
				text = flag ? "true" : "false";
				break;
			case long integer:
				text = integer.ToString(CultureInfo.InvariantCulture);
				break;
			case decimal number:
				var formatted = (number == 0 ? decimal.Abs(number) : number).ToString("F" + number.Scale.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

				if(!CheckDecimal(formatted, out _, out error))
					return false;

				text = formatted;
				break;
			case DateOnly date:
				text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
				break;
			case DateTimeOffset instant:
				text = instant.ToString(instant.Offset == TimeSpan.Zero ? "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'" : "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);
				break;
			default:
				return Fail(Error.Type, out error);
		}

		return true;
	}
	#endregion

	#region 十进制数
	private static ReadOnlySpan<char> Magnitude(string text) => text.StartsWith('-') ? text.AsSpan(1) : text;

	private static bool CheckDecimal(string text, out int scale, out Error error)
	{
		error = Error.None;
		var magnitude = Magnitude(text);
		int point = magnitude.IndexOf('.');
		var integer = point < 0 ? magnitude : magnitude[..point];
		var fraction = point < 0 ? default : magnitude[(point + 1)..];
		scale = fraction.Length;

		if(!Unsigned(integer) || (point >= 0 && !Digits(fraction)))
			return Fail(Error.Lexical, out error);

		// 只忽略系数的前导零，尾部零属于文件声明的精度。
		int digits = integer[0] == '0' ? fraction.TrimStart('0').Length : integer.Length + scale;

		if(scale > ResultSchema.MAXIMUM_PRECISION || digits > ResultSchema.MAXIMUM_PRECISION)
			return Fail(Error.Precision, out error);

		return true;
	}
	#endregion

	#region 日期时刻
	private static bool TryParseInstant(ReadOnlySpan<char> text, out DateTimeOffset value, out Error error)
	{
		value = default;
		error = Error.None;

		if(text.Length < 20 || !Matches(text[..19], "####-##-##T##:##:##"))
			return Fail(Error.Lexical, out error);

		bool utc = text[^1] == 'Z';
		int end = text.Length - (utc ? 1 : 6);

		if(!utc && (end < 19 || text[end] is not ('+' or '-') || !Matches(text[(end + 1)..], "##:##")))
			return Fail(Error.Lexical, out error);

		if(end > 19 && (text[19] != '.' || !Digits(text[20..end])))
			return Fail(Error.Lexical, out error);

		if(end > 27)
			return Fail(Error.Precision, out error);

		if(!utc && (text[end + 4] > '5' || text.Slice(end + 1, 5).SequenceCompareTo("14:00") > 0))
			return Fail(Error.Range, out error);

		var format = utc ? "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'" : "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz";

		if(!DateTimeOffset.TryParseExact(text, format, CultureInfo.InvariantCulture, utc ? DateTimeStyles.AssumeUniversal : DateTimeStyles.None, out value))
			return Fail(Error.Range, out error);

		return true;
	}

	private static bool Matches(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern)
	{
		if(text.Length != pattern.Length)
			return false;

		for(int i = 0; i < text.Length; i++)
		{
			if(pattern[i] == '#' ? !char.IsAsciiDigit(text[i]) : pattern[i] != text[i])
				return false;
		}

		return true;
	}
	#endregion
}
