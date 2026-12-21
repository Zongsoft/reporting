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

/// <summary>声明可供报表查询引用的逻辑数据源。</summary>
/// <param name="name">报表内的数据源名称。</param>
/// <param name="driver">预期的驱动标识。</param>
/// <param name="reference">由宿主在工作区内解析的来源引用。</param>
public sealed class DataSourceDefinition(string name, string driver, string reference) : IEquatable<DataSourceDefinition>
{
	/// <summary>获取报表内的数据源名称。</summary>
	public string Name { get; } = DefinitionUtility.Name(name);
	/// <summary>获取预期的驱动标识。</summary>
	public string Driver { get; } = DefinitionUtility.Name(driver);
	/// <summary>获取由宿主在工作区内解析的来源引用。</summary>
	public string Reference { get; } = DefinitionUtility.Reference(reference);

	public bool Equals(DataSourceDefinition? other) => other is not null &&
		this.Name == other.Name && this.Driver == other.Driver && this.Reference == other.Reference;
	public override bool Equals(object? obj) => obj is DataSourceDefinition other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Name, this.Driver, this.Reference);
	public override string ToString() => $"{this.Name}@{this.Driver}";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(DataSourceDefinition? left, DataSourceDefinition? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(DataSourceDefinition? left, DataSourceDefinition? right) => !(left == right);
}
