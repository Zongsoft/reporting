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

namespace Zongsoft.Reporting.Data.Calculations;

/// <summary>计算函数获准读取的一份已封存结果。</summary>
public sealed class CalculationInput
{
	internal CalculationInput(string alias, ResultSchema schema, long rowCount, IAsyncEnumerable<RecordBatch> batches)
	{
		this.Alias = alias;
		this.Schema = schema;
		this.RowCount = rowCount;
		this.Batches = batches;
	}

	/// <summary>获取计算定义中声明的输入别名。</summary>
	public string Alias { get; }
	/// <summary>获取输入的字段结构。</summary>
	public ResultSchema Schema { get; }
	/// <summary>获取输入封存时确认的行数。</summary>
	public long RowCount { get; }
	/// <summary>获取需要完整消费一次的批次序列。</summary>
	public IAsyncEnumerable<RecordBatch> Batches { get; }

	public override string ToString() => this.Alias;
}
