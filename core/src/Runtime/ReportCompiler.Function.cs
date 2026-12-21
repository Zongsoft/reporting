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
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Runtime;

partial class ReportCompiler
{
	partial class Dependencies
	{
		/// <summary>一个受信函数修订的静态输入输出契约。</summary>
		public sealed class Function
		{
			#region 构造函数
			private readonly RevisionReference _reference;

			private Function(RevisionReference reference, ImmutableArray<Input> inputs, ImmutableArray<ReportDefinition.Calculation.Key> keys,
				ImmutableArray<ReportDefinition.Calculation.Measure> measures, ResultSchema schema)
			{
				_reference = reference;
				this.Inputs = inputs;
				this.Keys = keys;
				this.Measures = measures;
				this.Schema = schema;

				using var hash = new DigestWriter("Function");
				hash.Number(inputs.Length);

				foreach(var input in inputs)
				{
					hash.Text(input.Alias);
					hash.Byte(1); // 所有角色均须完整消费。
					hash.Schema(input.Schema, false);
				}

				hash.Number(keys.Length);
				foreach(var key in keys)
					hash.Text(key.Field);

				hash.Number(measures.Length);
				foreach(var measure in measures)
				{
					hash.Text(measure.Field);
					hash.Byte((byte)measure.Aggregate);
				}

				hash.Schema(schema, false);
				this.Requirement = new(Kind.Function, reference.Reference, reference.Revision, hash.Content());
			}
			#endregion

			#region 公共属性
			/// <summary>获取区域比较函数的第一修订。</summary>
			public static Function Compare { get; } = new(ReportDefinition.Calculation.Comparison.Reference,
				[new(ReportDefinition.Calculation.Comparison.LEFT, ReportDefinition.Calculation.Comparison.Required),
				 new(ReportDefinition.Calculation.Comparison.RIGHT, ReportDefinition.Calculation.Comparison.Required)],
				ReportDefinition.Calculation.Comparison.Keys, ReportDefinition.Calculation.Comparison.Measures, ReportDefinition.Calculation.Comparison.Schema);

			/// <summary>获取函数引用。</summary>
			public string Reference => _reference.Reference;
			/// <summary>获取固定修订。</summary>
			public int Revision => _reference.Revision;
			/// <summary>获取按算法约定排列的角色。</summary>
			public ImmutableArray<Input> Inputs { get; }
			/// <summary>获取匹配键。</summary>
			public ImmutableArray<ReportDefinition.Calculation.Key> Keys { get; }
			/// <summary>获取聚合度量。</summary>
			public ImmutableArray<ReportDefinition.Calculation.Measure> Measures { get; }
			/// <summary>获取默认输出结构。</summary>
			public ResultSchema Schema { get; }
			internal Requirement Requirement { get; }
			#endregion

			#region 公共方法
			/// <summary>获取固定引用。</summary>
			public RevisionReference ToReference() => _reference;

			/// <summary>按角色顺序给定各输入的结果名称，创建计算声明。</summary>
			public ReportDefinition.Calculation CreateCalculation(string name, params string[] results)
			{
				ArgumentNullException.ThrowIfNull(results);
				if(results.Length != this.Inputs.Length)
					throw new ArgumentException(Properties.Resources.Compilation_Contract_Message, nameof(results));

				return new(name, _reference, this.Inputs.Select((item, i) => new ReportDefinition.Calculation.Input(item.Alias, results[i])),
					this.Keys, this.Measures, this.Schema);
			}

			public override string ToString() => _reference.ToString();
			#endregion

			#region 嵌套类型
			/// <summary>计算角色及必须具备的列。</summary>
			public sealed class Input
			{
				internal Input(string alias, ResultSchema schema)
				{
					this.Alias = alias;
					this.Schema = schema;
				}

				/// <summary>获取角色名。</summary>
				public string Alias { get; }
				/// <summary>获取必需的列结构。</summary>
				public ResultSchema Schema { get; }

				/// <summary>检查实际输入，可附加其他列或调换列顺序。</summary>
				public bool Accepts(ResultSchema schema)
				{
					ArgumentNullException.ThrowIfNull(schema);
					return this.Schema.Fields.All(field => schema.TryGetField(field.Name, out var actual) && GetFieldMismatch(field, actual) == null);
				}

				public override string ToString() => $"{this.Alias} {this.Schema}";
			}
			#endregion
		}
	}
}
