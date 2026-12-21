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

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinition
{
	/// <summary>声明从数据集或前序计算产生的命名结果。</summary>
	public sealed class Calculation
	{
		#region 构造函数
		/// <summary>创建固定函数修订及输入、输出结构的计算声明。</summary>
		/// <param name="name">结果名称。</param>
		/// <param name="function">计算函数的固定修订。</param>
		/// <param name="inputs">按调用顺序排列的输入。</param>
		/// <param name="keys">各输入共有的键。</param>
		/// <param name="measures">需要汇总的度量。</param>
		/// <param name="schema">预期结果结构。</param>
		public Calculation(string name, RevisionReference function, IEnumerable<Input> inputs, IEnumerable<Key> keys,
			IEnumerable<Measure> measures, ResultSchema schema)
		{
			this.Name = DefinitionUtility.Name(name);
			this.Function = function ?? throw new ArgumentNullException(nameof(function));
			this.Inputs = DefinitionUtility.Snapshot(inputs);
			this.Keys = DefinitionUtility.Snapshot(keys);
			this.Measures = DefinitionUtility.Snapshot(measures);
			this.Schema = schema ?? throw new ArgumentNullException(nameof(schema));

			var aliases = new HashSet<string>(StringComparer.Ordinal);

			foreach(var input in this.Inputs)
			{
				if(!aliases.Add(input.Alias))
					throw new ArgumentException(Properties.Resources.Definition_Duplicate_Message, nameof(inputs));
			}
		}
		#endregion

		#region 公共属性
		/// <summary>获取结果名称。</summary>
		public string Name { get; }
		/// <summary>获取计算函数的固定修订。</summary>
		public RevisionReference Function { get; }
		/// <summary>获取按声明顺序排列的输入。</summary>
		public ImmutableArray<Input> Inputs { get; }
		/// <summary>获取用来匹配输入的键。</summary>
		public ImmutableArray<Key> Keys { get; }
		/// <summary>获取汇总度量。</summary>
		public ImmutableArray<Measure> Measures { get; }
		/// <summary>获取预期结果结构。</summary>
		public ResultSchema Schema { get; }
		#endregion

		#region 内置计算
		/// <summary>按区域比较实际值和目标值，差额为实际值减目标值。</summary>
		/// <param name="name">计算名称。</param>
		/// <param name="left">实际值结果名称。</param>
		/// <param name="right">目标值结果名称。</param>
		/// <returns>第一修订的区域比较声明。</returns>
		public static Calculation Compare(string name, string left, string right) =>
			new(name, Comparison.Reference, [new(Comparison.LEFT, left), new(Comparison.RIGHT, right)],
				Comparison.Keys, Comparison.Measures, Comparison.Schema);

		internal static class Comparison
		{
			internal const string LEFT = "left";
			internal const string RIGHT = "right";
			internal static readonly RevisionReference Reference = new("builtin/compare", 1);
			internal static readonly ImmutableArray<Key> Keys = [new("unit")];
			internal static readonly ImmutableArray<Measure> Measures = [new("amount", AggregateFunction.Sum)];
			internal static readonly ResultSchema Required = new(
			[
				new("unit", "Unit", FieldType.String, false, FieldRole.Dimension),
				new("amount", "Amount", FieldType.Decimal, false, FieldRole.Measure, 18, 2),
			]);
			internal static readonly ResultSchema Schema = new(
			[
				new("unit", "Unit", FieldType.String, false, FieldRole.Dimension),
				new("actualValue", "Actual", FieldType.Decimal, true, FieldRole.Measure, 20, 2),
				new("targetValue", "Target", FieldType.Decimal, true, FieldRole.Measure, 20, 2),
				new("variance", "Variance", FieldType.Decimal, true, FieldRole.Measure, 21, 2),
			]);
		}

		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Name} ({this.Function})";
		#endregion

		#region 嵌套类型
		/// <summary>引用一个已声明的结果。</summary>
		/// <param name="alias">函数内部的输入别名。</param>
		/// <param name="resultName">数据集或前序计算的名称。</param>
		public sealed class Input(string alias, string resultName)
		{
			/// <summary>获取函数内部的输入别名。</summary>
			public string Alias { get; } = DefinitionUtility.Name(alias);
			/// <summary>获取数据集或前序计算的名称。</summary>
			public string ResultName { get; } = DefinitionUtility.Name(resultName);

			public override string ToString() => $"{this.Alias} <- {this.ResultName}";
		}

		/// <summary>声明参与匹配的键字段。</summary>
		/// <param name="field">键字段名称。</param>
		public sealed class Key(string field)
		{
			/// <summary>获取键字段名称。</summary>
			public string Field { get; } = DefinitionUtility.Name(field);

			public override string ToString() => this.Field;
		}

		/// <summary>声明计算需要汇总的字段。</summary>
		/// <param name="field">度量字段名称。</param>
		/// <param name="aggregate">求和或计数方式。</param>
		public sealed class Measure(string field, AggregateFunction aggregate)
		{
			/// <summary>获取度量字段名称。</summary>
			public string Field { get; } = DefinitionUtility.Name(field);
			/// <summary>获取求和或计数方式。</summary>
			public AggregateFunction Aggregate { get; } = IsAggregate(aggregate) ?
				aggregate : throw new ArgumentOutOfRangeException(nameof(aggregate));

			internal static bool IsAggregate(AggregateFunction aggregate) => aggregate is AggregateFunction.Sum or AggregateFunction.Count;

			public override string ToString() => $"{this.Aggregate}({this.Field})";
		}
		#endregion
	}
}
