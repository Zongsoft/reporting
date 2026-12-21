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
using System.Text.Json.Serialization;
using System.Diagnostics.CodeAnalysis;

namespace Zongsoft.Reporting.Data;

public enum FieldType { String, Int64, Decimal, Boolean, Date, Instant }
public enum FieldRole { Dimension, Measure, Detail }

/// <summary>定义按声明顺序排列的结果字段。</summary>
public sealed class ResultSchema : IEquatable<ResultSchema>
{
	#region 常量定义
	internal const int MAXIMUM_PRECISION = 28;
	#endregion

	#region 私有变量
	private readonly Dictionary<string, int> _fields;
	#endregion

	#region 构造函数
	// JSON 构造参数须与只读属性具有相同的类型，仍由公共构造函数核实字段。
	[JsonConstructor]
	private ResultSchema(ImmutableArray<ResultField> fields) : this((IEnumerable<ResultField>)fields) { }

	/// <summary>按声明顺序保存并检查结果字段。</summary>
	/// <param name="fields">至少包含一列的字段序列，同一结果中的标识按大小写精确区分。</param>
	public ResultSchema(IEnumerable<ResultField> fields)
	{
		ArgumentNullException.ThrowIfNull(fields);

		if(fields is ImmutableArray<ResultField> { IsDefault: true })
			throw new ArgumentException(Properties.Resources.Schema_FieldsRequired_Message, nameof(fields));

		this.Fields = fields.ToImmutableArray();

		if(this.Fields.IsEmpty)
			throw new ArgumentException(Properties.Resources.Schema_FieldsRequired_Message, nameof(fields));

		_fields = new(this.Fields.Length, StringComparer.Ordinal);

		foreach(var field in this.Fields)
		{
			ArgumentNullException.ThrowIfNull(field);
			Definitions.DefinitionUtility.Name(field.Name, nameof(fields));
			Definitions.DefinitionUtility.Label(field.Label, nameof(fields));

			if(!Enum.IsDefined(field.Type) || !Enum.IsDefined(field.Role))
				throw new ArgumentException(string.Format(Properties.Resources.Schema_InvalidField_Message, field.Name), nameof(fields));

			if(!_fields.TryAdd(field.Name, _fields.Count))
				throw new ArgumentException(string.Format(Properties.Resources.Schema_DuplicateField_Message, field.Name), nameof(fields));

			var error = CheckPrecision(field.Type, field.Precision, field.Scale);

			if(error == PrecisionError.NotDecimal)
				throw new ArgumentException(Properties.Resources.Schema_DecimalOnly_Message, nameof(fields));

			if(error != PrecisionError.None)
				throw new ArgumentException(string.Format(Properties.Resources.Schema_InvalidPrecision_Message, field.Name), nameof(fields));
		}
	}
	#endregion

	#region 公共属性
	/// <summary>获取按行中取值顺序排列的字段。</summary>
	public ImmutableArray<ResultField> Fields { get; }
	#endregion

	#region 公共方法
	/// <summary>按区分大小写的字段名称查找列声明。</summary>
	/// <param name="name">字段名称。</param>
	/// <param name="field">找到的字段。</param>
	/// <returns>当前结果包含该字段时为真。</returns>
	public bool TryGetField(string name, [NotNullWhen(true)] out ResultField? field)
	{
		field = _fields.TryGetValue(name, out var index) ? this.Fields[index] : null;
		return field != null;
	}

	internal int IndexOf(string name) => _fields.GetValueOrDefault(name, -1);
	#endregion

	#region 内部方法
	internal static PrecisionError CheckPrecision(FieldType type, byte? precision, byte? scale)
	{
		if(type != FieldType.Decimal)
			return precision.HasValue || scale.HasValue ? PrecisionError.NotDecimal : PrecisionError.None;

		if(!precision.HasValue)
			return PrecisionError.MissingPrecision;

		if(precision.Value is 0 or > MAXIMUM_PRECISION)
			return PrecisionError.InvalidPrecision;

		if(!scale.HasValue)
			return PrecisionError.MissingScale;

		return scale.Value > precision.Value ? PrecisionError.ScaleExceedsPrecision : PrecisionError.None;
	}
	#endregion

	#region 重写方法
	/// <summary>按列顺序比较字段的名称、标签、类型、可空性、角色及精度设置。</summary>
	/// <param name="other">待比较的结果结构。</param>
	/// <returns>字段顺序和全部字段声明相同时为真。</returns>
	public bool Equals(ResultSchema? other) => ReferenceEquals(this, other) ||
		other is not null && this.Fields.AsSpan().SequenceEqual(other.Fields.AsSpan());

	public override bool Equals(object? obj) => obj is ResultSchema other && this.Equals(other);

	public override int GetHashCode()
	{
		var hash = new HashCode();

		foreach(var field in this.Fields)
			hash.Add(field);

		return hash.ToHashCode();
	}

	public override string ToString() => $"Fields[{this.Fields.Length}]";
	#endregion

	#region 符号重载
	/// <summary>比较两个结果结构是否相等。</summary>
	/// <param name="left">左侧结构。</param>
	/// <param name="right">右侧结构。</param>
	/// <returns>两者相等时为真。</returns>
	public static bool operator ==(ResultSchema? left, ResultSchema? right) => Equals(left, right);

	/// <summary>比较两个结果结构是否不同。</summary>
	/// <param name="left">左侧结构。</param>
	/// <param name="right">右侧结构。</param>
	/// <returns>两者不等时为真。</returns>
	public static bool operator !=(ResultSchema? left, ResultSchema? right) => !(left == right);
	#endregion

	#region 嵌套类型
	internal enum PrecisionError
	{
		None,
		NotDecimal,
		MissingPrecision,
		InvalidPrecision,
		MissingScale,
		ScaleExceedsPrecision,
	}
	#endregion
}
