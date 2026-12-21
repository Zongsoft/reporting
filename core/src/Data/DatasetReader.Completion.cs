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

partial class DatasetReader
{
	#region 推进结果
	/// <summary>驱动一次推进的结果。默认值既没有数据也没有终点，属于协议错误。</summary>
	protected readonly struct Step
	{
		private Step(RecordBatch? batch, EndInfo? info)
		{
			this.Batch = batch;
			this.Info = info;
		}

		internal RecordBatch? Batch { get; }
		internal EndInfo? Info { get; }

		/// <summary>交付一个结构完整的批次。</summary>
		public static Step Next(RecordBatch batch) => new(batch ?? throw new ArgumentNullException(nameof(batch)), null);
		/// <summary>报告已核实的终点。</summary>
		public static Step End(long? expectedRows = null, string? version = null, DateTimeOffset? cutoffTime = null) =>
			End(expectedRows == null && version == null && cutoffTime == null ? EndInfo.Empty : new EndInfo(expectedRows, version, cutoffTime));
		/// <summary>报告包含来源事实的终点。</summary>
		public static Step End(EndInfo info) => new(null, info ?? throw new ArgumentNullException(nameof(info)));
	}
	#endregion

	#region 终点信息
	/// <summary>来自同一授权范围和同一数据版本的终点信息。</summary>
	public sealed class EndInfo
	{
		internal static readonly EndInfo Empty = new();

		/// <summary>未提供预期总数表示来源无法独立提供行数。</summary>
		public EndInfo(long? expectedRows = null, string? version = null, DateTimeOffset? cutoffTime = null)
		{
			if(expectedRows < 0)
				throw new ArgumentOutOfRangeException(nameof(expectedRows));

			this.ExpectedRows = expectedRows;
			this.Version = version;
			this.CutoffTime = cutoffTime;
		}

		/// <summary>获取来源声明的总行数。</summary>
		public long? ExpectedRows { get; }
		/// <summary>获取来源版本。</summary>
		public string? Version { get; }
		/// <summary>获取数据截止时刻。</summary>
		public DateTimeOffset? CutoffTime { get; }
	}
	#endregion

	#region 完成信息
	/// <summary>由读取器核实的终点与已交付的批次、行数。</summary>
	public sealed class Completion
	{
		internal Completion(long batches, long rows, EndInfo end)
		{
			this.BatchCount = batches;
			this.RowCount = rows;
			this.ExpectedRows = end.ExpectedRows;
			this.Version = end.Version;
			this.CutoffTime = end.CutoffTime;
		}

		/// <summary>获取包含空批次的交付批数。</summary>
		public long BatchCount { get; }
		/// <summary>获取已交付的总行数。</summary>
		public long RowCount { get; }
		/// <summary>获取来源声明的总行数。</summary>
		public long? ExpectedRows { get; }
		/// <summary>获取来源版本。</summary>
		public string? Version { get; }
		/// <summary>获取数据截止时刻。</summary>
		public DateTimeOffset? CutoffTime { get; }

		public override string ToString() => $"{this.BatchCount}/{this.RowCount}";
	}
	#endregion
}
