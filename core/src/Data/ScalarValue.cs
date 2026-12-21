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

namespace Zongsoft.Reporting.Data;

internal static class ScalarValue
{
	private static readonly decimal[] _powersOfTen = GetPowersOfTen();

	public static bool Matches(ResultField field, object? value) => value == null ? field.Nullable :
		Matches(field.Type, value) && (value is not decimal number || Fits(number, field.Precision!.Value, field.Scale!.Value));

	public static bool Matches(FieldType type, object value) => type switch
	{
		FieldType.String => value is string,
		FieldType.Int64 => value is long,
		FieldType.Decimal => value is decimal,
		FieldType.Boolean => value is bool,
		FieldType.Date => value is DateOnly,
		FieldType.Instant => value is DateTimeOffset,
		_ => false,
	};

	public static bool Fits(decimal number, int precision, int scale) =>
		decimal.Abs(number) < _powersOfTen[precision - scale] && (number.Scale <= scale || decimal.Round(number, scale) == number);

	private static decimal[] GetPowersOfTen()
	{
		var values = new decimal[ResultSchema.MAXIMUM_PRECISION + 1];
		values[0] = 1m;

		for(int i = 1; i < values.Length; i++)
			values[i] = values[i - 1] * 10m;

		return values;
	}
}
