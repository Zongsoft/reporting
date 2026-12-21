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

/// <summary>描述结果中的一列。字段比较包含标签、角色和数值精度。</summary>
/// <param name="name">列在当前结果中的名称。</param>
/// <param name="label">展示标签。</param>
/// <param name="type">字段的标量类型。</param>
/// <param name="nullable">是否允许字段值为 <c>null</c>。</param>
/// <param name="role">字段在结果中的用途。</param>
/// <param name="precision">十进制字段允许的总位数，其他类型为 <c>null</c>。</param>
/// <param name="scale">十进制字段允许的小数位数，其他类型为 <c>null</c>。</param>
public sealed class ResultField(string name, string label, FieldType type, bool nullable, FieldRole role, byte? precision = null, byte? scale = null) : IEquatable<ResultField>
{
	#region 公共属性
	/// <summary>获取列在当前结果中的名称。</summary>
	public string Name { get; } = name;
	/// <summary>获取展示标签。</summary>
	public string Label { get; } = label;
	/// <summary>获取字段的标量类型。</summary>
	public FieldType Type { get; } = type;
	/// <summary>获取一个值，指示是否允许字段值为 <c>null</c>。</summary>
	public bool Nullable { get; } = nullable;
	/// <summary>获取字段在结果中的用途。</summary>
	public FieldRole Role { get; } = role;
	/// <summary>获取十进制字段允许的总位数，其他类型为 <c>null</c>。</summary>
	public byte? Precision { get; } = precision;
	/// <summary>获取十进制字段允许的小数位数，其他类型为 <c>null</c>。</summary>
	public byte? Scale { get; } = scale;
	#endregion

	#region 重写方法
	public bool Equals(ResultField? other) => other is not null &&
		this.Name == other.Name && this.Label == other.Label && this.Type == other.Type &&
		this.Nullable == other.Nullable && this.Role == other.Role &&
		this.Precision == other.Precision && this.Scale == other.Scale;
	public override bool Equals(object? obj) => obj is ResultField other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Name, this.Label, this.Type, this.Nullable, this.Role, this.Precision, this.Scale);

	public override string ToString()
	{
		var suffix = this.Nullable ? "?" : string.Empty;
		return this.Type == FieldType.Decimal ?
			$"{this.Name} {this.Type}({this.Precision},{this.Scale}){suffix}" :
			$"{this.Name} {this.Type}{suffix}";
	}

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(ResultField? left, ResultField? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(ResultField? left, ResultField? right) => !(left == right);
	#endregion
}
