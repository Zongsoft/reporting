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
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data;

/// <summary>描述获准查询或共享修订公开的输入约束和选定结果的结构。</summary>
public sealed class QueryDescriptor
{
	#region 私有变量
	private readonly Dictionary<string, Parameter> _parameters;
	#endregion

	#region 构造函数
	/// <summary>按目标声明顺序保存查询形参。</summary>
	/// <param name="parameters">公开的形参序列，允许为空序列。</param>
	/// <param name="schema">已选定的查询结果结构。</param>
	public QueryDescriptor(IEnumerable<Parameter> parameters, ResultSchema schema)
	{
		ArgumentNullException.ThrowIfNull(parameters);
		this.Schema = schema ?? throw new ArgumentNullException(nameof(schema));

		if(parameters is ImmutableArray<Parameter> { IsDefault: true })
			throw new ArgumentException(Properties.Resources.Definition_Required_Message, nameof(parameters));

		this.Parameters = parameters.ToImmutableArray();
		_parameters = new(this.Parameters.Length, StringComparer.Ordinal);

		foreach(var parameter in this.Parameters)
		{
			ArgumentNullException.ThrowIfNull(parameter);

			if(!_parameters.TryAdd(parameter.Name, parameter))
				throw new ArgumentException(string.Format(Properties.Resources.Query_DuplicateArgument_Message, parameter.Name), nameof(parameters));
		}
	}
	#endregion

	#region 公共属性
	/// <summary>获取按目标声明顺序排列的公开形参。</summary>
	public ImmutableArray<Parameter> Parameters { get; }
	/// <summary>获取选定结果的结构。</summary>
	public ResultSchema Schema { get; }
	#endregion

	#region 查找方法
	/// <summary>按区分大小写的名称查找公开形参。</summary>
	/// <param name="name">目标形参的规范名称。</param>
	/// <param name="parameter">找到的形参。</param>
	/// <returns>存在该形参时为真。</returns>
	public bool TryGetParameter(string name, [NotNullWhen(true)] out Parameter? parameter) => _parameters.TryGetValue(name, out parameter);
	#endregion

	#region 重写方法
	public override string ToString() => $"Parameters[{this.Parameters.Length}] {this.Schema}";
	#endregion

	#region 嵌套类型
	/// <summary>表示一个查询形参。未建立映射时能否省略与是否接受空值分别声明。</summary>
	public sealed class Parameter
	{
		#region 构造函数
		/// <summary>创建公开形参的逻辑约束。</summary>
		/// <param name="name">形参的规范名称。</param>
		/// <param name="type">输入标量类型。</param>
		/// <param name="nullable">是否接受显式空值。</param>
		/// <param name="canOmit">未映射时是否允许省略。</param>
		/// <param name="length">字符串长度上限，以 UTF-16 代码单元计。</param>
		/// <param name="precision">十进制总位数。</param>
		/// <param name="scale">十进制小数位数。</param>
		public Parameter(string name, FieldType type, bool nullable, bool canOmit = false, int? length = null, byte? precision = null, byte? scale = null)
		{
			this.Name = DefinitionUtility.Name(name);
			this.Type = DefinitionUtility.Defined(type);

			if(length.HasValue && (type != FieldType.String || length <= 0))
				throw new ArgumentOutOfRangeException(nameof(length));

			if((precision.HasValue || scale.HasValue) &&
				ResultSchema.CheckPrecision(type, precision, scale) != ResultSchema.PrecisionError.None)
				throw new ArgumentException(string.Format(Properties.Resources.Schema_InvalidPrecision_Message, name), nameof(precision));

			this.Nullable = nullable;
			this.CanOmit = canOmit;
			this.Length = length;
			this.Precision = precision;
			this.Scale = scale;
		}
		#endregion

		#region 公共属性
		/// <summary>获取形参名称。</summary>
		public string Name { get; }
		/// <summary>获取逻辑标量类型。</summary>
		public FieldType Type { get; }
		/// <summary>获取是否接受显式空值。</summary>
		public bool Nullable { get; }
		/// <summary>获取未映射时是否允许省略此形参。</summary>
		public bool CanOmit { get; }
		/// <summary>获取字符串长度上限。</summary>
		public int? Length { get; }
		/// <summary>获取十进制总位数。</summary>
		public byte? Precision { get; }
		/// <summary>获取十进制小数位数。</summary>
		public byte? Scale { get; }
		#endregion

		#region 内部方法
		internal bool Accepts(object? value)
		{
			if(value == null)
				return this.Nullable;

			if(!ScalarValue.Matches(this.Type, value))
				return false;

			return value switch
			{
				string text when this.Length.HasValue => text.Length <= this.Length,
				decimal number when this.Precision.HasValue => ScalarValue.Fits(number, this.Precision.Value, this.Scale!.Value),
				_ => true,
			};
		}
		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Name} {this.Type}{(this.Nullable ? "?" : string.Empty)}";
		#endregion
	}
	#endregion
}
