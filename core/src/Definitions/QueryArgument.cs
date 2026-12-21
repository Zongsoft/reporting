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

namespace Zongsoft.Reporting.Definitions;

/// <summary>将一个报表参数显式映射到一个查询入参。</summary>
/// <param name="name">驱动接收的入参名称。</param>
/// <param name="parameterName">提供值的报表参数名称。</param>
public sealed class QueryArgument(string name, string parameterName) : IEquatable<QueryArgument>
{
	/// <summary>获取驱动接收的入参名称。</summary>
	public string Name { get; } = DefinitionUtility.Name(name);
	/// <summary>获取提供值的报表参数名称。</summary>
	public string ParameterName { get; } = DefinitionUtility.Name(parameterName);

	public bool Equals(QueryArgument? other) => other is not null && this.Name == other.Name && this.ParameterName == other.ParameterName;
	public override bool Equals(object? obj) => obj is QueryArgument other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Name, this.ParameterName);
	public override string ToString() => $"{this.Name} <- {this.ParameterName}";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(QueryArgument? left, QueryArgument? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(QueryArgument? left, QueryArgument? right) => !(left == right);
}
