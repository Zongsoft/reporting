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

namespace Zongsoft.Reporting.Data.Calculations;

/// <summary>先分别累计两侧的百分之一单位，再按区域并集输出。零值和缺侧用不同的状态表示。</summary>
internal sealed class CompareFunction(DatasetExecutor.Budget budget, long maxGroups) : CalculationFunction
{
	#region 私有变量
	private static readonly Int128 _limit = (Int128)100_000_000_000_000_000_000m;
	private readonly SortedDictionary<string, Totals> _groups = new(StringComparer.Ordinal);
	private long _reserved;
	#endregion

	#region 计算方法
	internal override int Count => _groups.Count;

	internal override void Accumulate(int role, ReadOnlySpan<object?> keys, ReadOnlySpan<object?> measures)
	{
		var unit = (string)keys[0]!;
		var amount = checked((decimal)measures[0]! * 100m);
		if(decimal.Truncate(amount) != amount)
			throw new InvalidDataException(Properties.Resources.Calculation_Overflow_Message);

		if(!_groups.TryGetValue(unit, out var totals))
		{
			if(_groups.Count >= maxGroups)
				throw new InvalidDataException(Properties.Resources.Calculation_Groups_Message);

			// 计入树节点、两侧合计、保留的键及引用。相同键再次出现不另作预留。
			long size = 192L + 2L * unit.Length;
			if(!budget.TryReserve(size))
				throw new InsufficientMemoryException(Properties.Resources.Execution_Memory_Message);

			_reserved += size;
			_groups.Add(unit, totals = new());
		}

		if(role == 0)
			totals.Left = checked((totals.Left ?? 0) + (Int128)amount);
		else
			totals.Right = checked((totals.Right ?? 0) + (Int128)amount);
	}

	internal override IEnumerable<ImmutableArray<object?>> GetRows()
	{
		using var iterator = _groups.GetEnumerator();
		bool more = iterator.MoveNext();

		while(more)
		{
			var (unit, totals) = iterator.Current;
			var left = Convert(totals.Left, _limit);
			var right = Convert(totals.Right, _limit);
			var variance = Convert(checked(totals.Left - totals.Right), _limit * 10);
			more = iterator.MoveNext();
			this.NextRowBytes = more ? Measure(iterator.Current.Key, iterator.Current.Value) : 0;
			yield return [unit, left, right, variance];
		}
	}

	// 与 RecordBatch 的四列估算一致，先检查下一组，避免构造超出余额的待发记录。
	private static long Measure(string unit, Totals totals) =>
		RecordBatch.Measure(4, unit.Length, totals.Left != null && totals.Right != null ? 3 : 1);

	private static decimal? Convert(Int128? value, Int128 limit)
	{
		if(!value.HasValue)
			return null;
		if(value <= -limit || value >= limit)
			throw new OverflowException(Properties.Resources.Calculation_Overflow_Message);

		return checked((decimal)value.Value) / 100m;
	}
	#endregion

	#region 资源释放
	public override void Dispose()
	{
		_groups.Clear();
		budget.Release(_reserved);
		_reserved = 0;
	}
	#endregion

	#region 嵌套类型
	private sealed class Totals
	{
		public Int128? Left;
		public Int128? Right;
	}
	#endregion
}
