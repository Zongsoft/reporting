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

using Zongsoft.IO.Compression;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Data.Calculations;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Runtime;

partial class ReportExecutor
{
	/// <summary>单次执行使用的可信宿主输入。各工厂须在每次调用时创建独立读取器。</summary>
	public sealed class Input
	{
		#region 构造函数
		/// <summary>固定供数槽和显式参数。查询与计算由宿主提供已授权的实现。</summary>
		public Input(IEnumerable<Slot>? slots = null, IReadOnlyDictionary<string, object?>? parameters = null)
		{
			this.Slots = slots?.ToImmutableDictionary(slot => slot.Name, StringComparer.Ordinal) ??
				ImmutableDictionary<string, Slot>.Empty;
			this.Parameters = parameters?.ToImmutableDictionary(StringComparer.Ordinal) ??
				ImmutableDictionary<string, object?>.Empty;
		}
		#endregion

		#region 公共属性
		/// <summary>获取按原名精确匹配的宿主输入槽。</summary>
		public IReadOnlyDictionary<string, Slot> Slots { get; }
		/// <summary>获取显式提供的参数。</summary>
		public IReadOnlyDictionary<string, object?> Parameters { get; }
		/// <summary>获取执行上限。</summary>
		public Limits Limits { get; init; } = new();
		/// <summary>获取新快照使用的压缩配置，默认关闭。</summary>
		public Compressor.Options Compression { get; init; }
		/// <summary>获取计划执行使用的可信查询目录与本次授权入口。</summary>
		public QueryHost? Host { get; init; }
		/// <summary>一次性定义入口的可信查询回调，不能替代编译计划的宿主。</summary>
		public Func<DatasetDefinition, ParameterValues, CancellationToken, ValueTask<DatasetReader>>? Query { get; init; }
		/// <summary>根据固定的函数修订生成计算输出。每个声明的输入须完整读取一次。</summary>
		public Func<ReportDefinition.Calculation, IReadOnlyList<CalculationInput>, CancellationToken, ValueTask<DatasetReader>>? Calculate { get; init; }
		#endregion

		#region 嵌套类型
		/// <summary>一个命名供数槽。结构相同、引用同一槽的结果共用一次读取。</summary>
		public sealed class Slot
		{
			/// <summary>根据名称、预期结构和来源工厂声明宿主供数。</summary>
			public Slot(string name, ResultSchema schema, Func<CancellationToken, ValueTask<DatasetReader>> openAsync) :
				this(name, schema, (_, cancellation) => openAsync(cancellation))
			{
				ArgumentNullException.ThrowIfNull(openAsync);
				if(!openAsync.HasSingleTarget)
					throw new ArgumentException(Properties.Resources.Dataset_SingleTarget_Message, nameof(openAsync));
			}

			private Slot(string name, ResultSchema schema, Func<DatasetReader.Limits, CancellationToken, ValueTask<DatasetReader>> openAsync)
			{
				this.Name = DefinitionUtility.Name(name);
				this.Schema = schema ?? throw new ArgumentNullException(nameof(schema));
				this.OpenAsync = openAsync ?? throw new ArgumentNullException(nameof(openAsync));

				if(!openAsync.HasSingleTarget)
					throw new ArgumentException(Properties.Resources.Dataset_SingleTarget_Message, nameof(openAsync));
			}

			/// <summary>获取槽名称。</summary>
			public string Name { get; }
			/// <summary>获取结果结构。</summary>
			public ResultSchema Schema { get; }
			internal Func<DatasetReader.Limits, CancellationToken, ValueTask<DatasetReader>> OpenAsync { get; }

			/// <summary>打开供数槽时使用本次剩余行数和工作区额度。</summary>
			public static Slot FromReader(string name, ResultSchema schema, Func<DatasetReader.Limits, CancellationToken, ValueTask<DatasetReader>> openAsync) =>
				new(name, schema, openAsync);

			/// <summary>用一个已有批次供数，适用于包含结构的零行结果。</summary>
			public static Slot From(string name, RecordBatch batch)
			{
				ArgumentNullException.ThrowIfNull(batch);
				return new(name, batch.Schema, _ => ValueTask.FromResult(DatasetReader.Create(batch.Schema,
					new[] { batch }.ToAsyncEnumerable(), new(batch.Rows.Length))));
			}

			public override string ToString() => this.Name;
		}
		#endregion
	}

	/// <summary>每次执行的上限。工作区、保留结果和持久化字节分别计量。</summary>
	public sealed class Limits
	{
		#region 公共属性
		/// <summary>获取每份物理正文允许接收的最大行数。</summary>
		public long MaxRows { get; init; } = 1_000_000;
		/// <summary>获取本次执行的物理产出行数上限，包含计算输出，同槽别名只计一次。</summary>
		public long MaxTotalRows { get; init; } = 10_000_000;
		/// <summary>获取每份物理正文允许接收的最大批数，包含空批次。</summary>
		public long MaxBatches { get; init; } = 65_536;
		/// <summary>获取每项计算允许的最大分组数。</summary>
		public int MaxGroups { get; init; } = 100_000;
		/// <summary>获取读写工作区的总字节上限。</summary>
		public long WorkingBytes { get; init; } = 16 * 1024 * 1024;
		/// <summary>获取内存结果的保留字节上限。</summary>
		public long RetainedBytes { get; init; } = 64 * 1024 * 1024;
		/// <summary>获取快照原始字节上限。</summary>
		public long RawBytes { get; init; } = 1024L * 1024 * 1024;
		/// <summary>获取快照实际存储字节上限。</summary>
		public long StoredBytes { get; init; } = 1024L * 1024 * 1024;
		/// <summary>获取分片每批解码的工作字节上限。</summary>
		public int BatchBytes { get; init; } = 1024 * 1024;
		/// <summary>获取分片每批最多解码的行数。</summary>
		public int BatchRows { get; init; } = 1024;
		#endregion

		#region 内部方法
		internal void Validate()
		{
			ArgumentOutOfRangeException.ThrowIfNegative(this.MaxRows);
			ArgumentOutOfRangeException.ThrowIfNegative(this.MaxTotalRows);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.MaxBatches);
			ArgumentOutOfRangeException.ThrowIfNegative(this.MaxGroups);
			ArgumentOutOfRangeException.ThrowIfNegative(this.WorkingBytes);
			ArgumentOutOfRangeException.ThrowIfNegative(this.RetainedBytes);
			ArgumentOutOfRangeException.ThrowIfNegative(this.RawBytes);
			ArgumentOutOfRangeException.ThrowIfNegative(this.StoredBytes);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.BatchBytes);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.BatchRows);
		}
		#endregion
	}
}
