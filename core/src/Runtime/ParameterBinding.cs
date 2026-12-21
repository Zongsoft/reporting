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

namespace Zongsoft.Reporting.Runtime;

/// <summary>指定宿主为单个报表参数确定的类型与可空性。</summary>
/// <param name="name">区分大小写的报表参数名称。</param>
/// <param name="type">参数的标量类型。</param>
/// <param name="nullable">是否接受显式的 <c>null</c> 值。</param>
public sealed class ParameterBinding(string name, FieldType type, bool nullable = false) : IEquatable<ParameterBinding>
{
	/// <summary>获取区分大小写的报表参数名称。</summary>
	public string Name { get; } = name;
	/// <summary>获取参数的标量类型。</summary>
	public FieldType Type { get; } = type;
	/// <summary>获取一个值，指示是否接受显式的 <c>null</c> 值。</summary>
	public bool Nullable { get; } = nullable;

	public bool Equals(ParameterBinding? other) => other is not null &&
		this.Name == other.Name && this.Type == other.Type && this.Nullable == other.Nullable;
	public override bool Equals(object? obj) => obj is ParameterBinding other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Name, this.Type, this.Nullable);
	public override string ToString() => $"{this.Name} {this.Type}{(this.Nullable ? "?" : string.Empty)}";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(ParameterBinding? left, ParameterBinding? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(ParameterBinding? left, ParameterBinding? right) => !(left == right);
}
