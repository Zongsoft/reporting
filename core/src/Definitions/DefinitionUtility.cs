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
using System.Runtime.CompilerServices;

namespace Zongsoft.Reporting.Definitions;

internal static class DefinitionUtility
{
	#region 常量定义
	public const int MAXIMUM_NAME_LENGTH = 64;
	public const int MAXIMUM_REFERENCE_LENGTH = 160;
	public const int MAXIMUM_LABEL_LENGTH = 256;
	public const int MAXIMUM_TEXT_LENGTH = 65536;
	#endregion

	#region 标量判断
	public static bool IsName(string? value) => IsIdentifier(value, false);
	public static bool IsReference(string? value) => IsIdentifier(value, true);
	public static bool IsLabel(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= MAXIMUM_LABEL_LENGTH;
	public static bool IsText(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= MAXIMUM_TEXT_LENGTH;
	public static bool IsColor(string? value) => value is { Length: 7 } && value[0] == '#' && !value.AsSpan(1).ContainsAnyExcept("0123456789ABCDEFabcdef");
	#endregion

	#region 标量检查
	public static string Name(string name, [CallerArgumentExpression(nameof(name))] string? parameter = null)
	{
		if(!IsName(name))
			throw new ArgumentException(Properties.Resources.Definition_InvalidName_Message, parameter);

		return name;
	}

	public static string Reference(string reference, [CallerArgumentExpression(nameof(reference))] string? parameter = null)
	{
		if(!IsReference(reference))
			throw new ArgumentException(Properties.Resources.Definition_InvalidReference_Message, parameter);

		return reference;
	}

	public static string Label(string label, [CallerArgumentExpression(nameof(label))] string? parameter = null)
	{
		if(!IsLabel(label))
			throw new ArgumentException(Properties.Resources.Definition_InvalidLabel_Message, parameter);

		return label;
	}

	public static string Text(string text, [CallerArgumentExpression(nameof(text))] string? parameter = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text, parameter);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MAXIMUM_TEXT_LENGTH, parameter);
		return text;
	}

	public static string Color(string color, [CallerArgumentExpression(nameof(color))] string? parameter = null)
	{
		if(!IsColor(color))
			throw new ArgumentException(Properties.Resources.Definition_InvalidColor_Message, parameter);

		return color;
	}

	public static int Positive(int value, [CallerArgumentExpression(nameof(value))] string? parameter = null)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, parameter);
		return value;
	}

	public static T Defined<T>(T value, [CallerArgumentExpression(nameof(value))] string? parameter = null) where T : struct, Enum =>
		Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(parameter);
	#endregion

	#region 集合检查
	public static ImmutableArray<T> Snapshot<T>(IEnumerable<T> items, [CallerArgumentExpression(nameof(items))] string? parameter = null) where T : class
	{
		ArgumentNullException.ThrowIfNull(items, parameter);

		if(items is ImmutableArray<T> { IsDefault: true })
			throw new ArgumentException(Properties.Resources.Definition_Required_Message, parameter);

		var result = items.ToImmutableArray();

		if(result.IsEmpty || result.Contains(null!))
			throw new ArgumentException(Properties.Resources.Definition_Required_Message, parameter);

		return result;
	}
	#endregion

	#region 私有方法
	private static bool IsIdentifier(string? value, bool reference)
	{
		if(string.IsNullOrEmpty(value) || value.Length > (reference ? MAXIMUM_REFERENCE_LENGTH : MAXIMUM_NAME_LENGTH) || !(char.IsAsciiLetter(value[0]) || value[0] == '_'))
			return false;

		foreach(var character in value.AsSpan(1))
		{
			if(char.IsAsciiLetterOrDigit(character) || character is '_' or '-' || (reference && character is '.' or '/' or ':'))
				continue;

			return false;
		}

		return true;
	}
	#endregion
}
