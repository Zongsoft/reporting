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

/// <summary>已冻结的共享数据集。报表使用公开描述，受信宿主另行核验查询来源及批准修订。</summary>
public sealed partial class SharedDatasetDefinition
{
	#region 构造函数
	private SharedDatasetDefinition(Builder builder, Query binding)
	{
		this.Name = builder.Name;
		this.Title = builder.Title;
		this.Descriptor = new(builder.Parameters, new(builder.Fields));
		this.Binding = binding;
	}
	#endregion

	#region 公共属性
	/// <summary>获取数据集名称。</summary>
	public string Name { get; }
	/// <summary>获取显示标题。</summary>
	public string Title { get; }
	/// <summary>获取可供报表绑定的公开形参与结果结构。</summary>
	public QueryDescriptor Descriptor { get; }
	/// <summary>获取仅供维护者和受信宿主使用的底层查询声明。</summary>
	public Query Binding { get; }
	#endregion

	#region 构造方法
	/// <summary>创建一个尚未添加字段的构造器。</summary>
	/// <param name="name">共享数据集名称。</param>
	/// <param name="title">显示标题。</param>
	/// <returns>可逐项编辑的独立构造器。</returns>
	public static Builder CreateBuilder(string name, string title) => new(name, title);

	/// <summary>复制现有结果结构中的字段，创建没有公开参数和查询绑定的构造器。</summary>
	/// <param name="name">共享数据集名称。</param>
	/// <param name="title">显示标题。</param>
	/// <param name="schema">待复制的结果结构。</param>
	/// <returns>可逐项编辑的独立构造器。</returns>
	public static Builder CreateBuilder(string name, string title, ResultSchema schema)
	{
		ArgumentNullException.ThrowIfNull(schema);
		return new(name, title, schema);
	}

	/// <summary>从当前定义创建一个独立的可编辑副本。</summary>
	/// <returns>拥有独立列表的构造器。</returns>
	public Builder ToBuilder() => new(this);
	#endregion

	#region 重写方法
	public override string ToString() => this.Name;
	#endregion

	#region 嵌套类型
	/// <summary>描述单一来源上的底层查询和命令输入规则。</summary>
	public sealed class Query
	{
		internal Query(string source, string driver, QueryRequest request, ImmutableArray<Argument> arguments)
		{
			this.Source = source;
			this.Driver = driver;
			this.Request = request;
			this.Arguments = arguments;
		}

		/// <summary>获取逻辑来源引用。</summary>
		public string Source { get; }
		/// <summary>获取期望的驱动名。</summary>
		public string Driver { get; }
		/// <summary>获取完整的查询请求。</summary>
		public QueryRequest Request { get; }
		/// <summary>获取按定义声明顺序排列的命令输入规则。</summary>
		public ImmutableArray<Argument> Arguments { get; }

		public override string ToString() => $"{this.Driver} [{this.Arguments.Length}]";
	}

	/// <summary>声明一个命令目标形参的唯一取值方式。</summary>
	public abstract class Argument
	{
		private Argument(string name) => this.Name = DefinitionUtility.Name(name);

		/// <summary>获取底层命令的目标形参名。</summary>
		public string Name { get; }

		public sealed override string ToString() => $"{this.Name} ({this.GetType().Name})";

		/// <summary>从共享数据集的公开形参取值。</summary>
		/// <param name="name">命令目标形参名。</param>
		/// <param name="parameterName">共享数据集的公开形参名。</param>
		public sealed class Parameter(string name, string parameterName) : Argument(name)
		{
			/// <summary>获取公开形参名。</summary>
			public string ParameterName { get; } = DefinitionUtility.Name(parameterName);
		}

		/// <summary>固定一个有类型的不可变标量，包括显式空值。</summary>
		public sealed class Constant : Argument
		{
			/// <summary>创建固定输入规则。值须符合声明类型，目标可空性在绑定时检查。</summary>
			/// <param name="name">命令目标形参名。</param>
			/// <param name="type">标量类型。</param>
			/// <param name="value">值或显式空值。</param>
			public Constant(string name, FieldType type, object? value) : base(name)
			{
				this.Type = DefinitionUtility.Defined(type);

				if(value != null && !ScalarValue.Matches(type, value))
					throw new ArgumentException(string.Format(Properties.Resources.Parameter_InvalidValue_Message, name), nameof(value));

				this.Value = value;
			}

			/// <summary>获取标量类型。</summary>
			public FieldType Type { get; }
			/// <summary>获取固定值。</summary>
			public object? Value { get; }
		}

		/// <summary>要求受信宿主按批准的业务规则提供本次执行的值。</summary>
		/// <param name="name">命令目标形参名。</param>
		/// <param name="key">宿主规则的逻辑键。</param>
		public sealed class Host(string name, string key) : Argument(name)
		{
			/// <summary>获取宿主规则的逻辑键。</summary>
			public string Key { get; } = DefinitionUtility.Name(key);
		}

		/// <summary>明确要求省略此命令形参，不传递空值。</summary>
		/// <param name="name">命令目标形参名。</param>
		public sealed class Omitted(string name) : Argument(name) { }
	}
	#endregion
}
