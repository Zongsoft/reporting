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

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinition
{
	/// <summary>声明一次报表运行可接收的标量参数。必填性约束是否提交，可空性约束提交的值。</summary>
	public sealed class Parameter
	{
		#region 构造函数
		/// <summary>创建未设置默认值的参数。</summary>
		/// <param name="name">区分大小写的参数名称。</param>
		/// <param name="label">显示标签。</param>
		/// <param name="type">标量类型。</param>
		/// <param name="required">是否必须显式提交此参数。</param>
		/// <param name="nullable">是否允许空值。</param>
		public Parameter(string name, string label, FieldType type, bool required, bool nullable)
		{
			this.Name = DefinitionUtility.Name(name);
			this.Label = DefinitionUtility.Label(label);
			this.Type = DefinitionUtility.Defined(type);
			this.Required = required;
			this.Nullable = nullable;
		}

		/// <summary>为可省略的参数指定默认值，包括显式的空值。</summary>
		/// <param name="name">区分大小写的参数名称。</param>
		/// <param name="label">显示标签。</param>
		/// <param name="type">标量类型。</param>
		/// <param name="required">指定默认值时必须为 <c>false</c>。</param>
		/// <param name="nullable">是否允许空值。</param>
		/// <param name="defaultValue">未提交时使用的强类型标量。</param>
		public Parameter(string name, string label, FieldType type, bool required, bool nullable, object? defaultValue) :
			this(name, label, type, required, nullable)
		{
			if(CheckDefault(type, required, nullable, defaultValue) != DefaultError.None)
				throw new ArgumentException(Properties.Resources.Parameter_InvalidDefault_Message, nameof(defaultValue));

			this.HasDefaultValue = true;
			this.DefaultValue = defaultValue;
		}
		#endregion

		#region 公共属性
		/// <summary>获取参数名称。</summary>
		public string Name { get; }
		/// <summary>获取显示标签。</summary>
		public string Label { get; }
		/// <summary>获取标量类型。</summary>
		public FieldType Type { get; }
		/// <summary>获取一个值，指示调用方是否必须显式提交此参数。</summary>
		public bool Required { get; }
		/// <summary>获取一个值，指示是否允许空值。</summary>
		public bool Nullable { get; }
		/// <summary>获取一个值，指示是否声明了默认值。</summary>
		public bool HasDefaultValue { get; }
		/// <summary>获取缺省时使用的值。请通过 <see cref="HasDefaultValue"/> 区分未设置与显式空值。</summary>
		public object? DefaultValue { get; }
		#endregion

		#region 内部方法
		// 仅在已声明默认值时调用，未声明和显式 null 由调用方区分。
		internal static DefaultError CheckDefault(FieldType type, bool required, bool nullable, object? value)
		{
			if(required)
				return DefaultError.Required;

			if(value == null)
				return nullable ? DefaultError.None : DefaultError.NotNullable;

			return ScalarValue.Matches(type, value) ? DefaultError.None : DefaultError.TypeMismatch;
		}
		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Name} {this.Type}{(this.Nullable ? "?" : string.Empty)}";
		#endregion

		#region 嵌套类型
		internal enum DefaultError
		{
			None,
			Required,
			NotNullable,
			TypeMismatch,
		}
		#endregion
	}
}
