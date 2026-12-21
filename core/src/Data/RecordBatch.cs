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

namespace Zongsoft.Reporting.Data;

/// <summary>A batch of rows in schema order. Empty results retain their schema.</summary>
public sealed class RecordBatch
{
	internal const int OVERHEAD = 128;

	public RecordBatch(ResultSchema schema, ImmutableArray<ImmutableArray<object?>> rows)
	{
		ArgumentNullException.ThrowIfNull(schema);
		if(rows.IsDefault)
			throw new ArgumentException(Properties.Resources.Batch_RowsRequired_Message, nameof(rows));

		foreach(var row in rows)
			Validate(schema, row, nameof(rows));

		this.Schema = schema;
		this.Rows = rows;
	}

	public ResultSchema Schema { get; }
	public ImmutableArray<ImmutableArray<object?>> Rows { get; }

	#region 内部方法
	internal static void Validate(ResultSchema schema, ImmutableArray<object?> row, string parameter)
	{
		if(row.IsDefault || row.Length != schema.Fields.Length)
			throw new ArgumentException(Properties.Resources.Batch_InvalidWidth_Message, parameter);

		for(int i = 0; i < row.Length; i++)
		{
			var field = schema.Fields[i];
			if(!ScalarValue.Matches(field, row[i]))
				throw new ArgumentException(string.Format(Properties.Resources.Batch_InvalidValue_Message, field.Name), parameter);
		}
	}

	/// <summary>估计一行在批次中的保留开销，批次本身的固定费用由调用方单独计算。</summary>
	internal static long Measure(int columns, int textLength, int scalars) =>
		64L + (long)columns * IntPtr.Size + 32L + textLength * 2L + 40L * scalars;

	internal static long Measure(ImmutableArray<object?> row)
	{
		long size = 64L + (long)row.Length * IntPtr.Size;

		foreach(var value in row)
		{
			size += value switch
			{
				null => 0L,
				string text => 32L + text.Length * 2L,
				_ => 40L,
			};
		}

		return size;
	}
	#endregion
}
