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

/// <summary>声明一个数据集及其预期的结果结构。</summary>
/// <param name="name">数据集的结果名称。</param>
/// <param name="binding">生成或取得结果的绑定。</param>
/// <param name="schema">按返回顺序声明的结果结构。</param>
public sealed class DatasetDefinition(string name, DatasetBinding binding, ResultSchema schema) : IEquatable<DatasetDefinition>
{
	/// <summary>获取数据集的结果名称。</summary>
	public string Name { get; } = DefinitionUtility.Name(name);
	/// <summary>获取生成或取得结果的绑定。</summary>
	public DatasetBinding Binding { get; } = binding ?? throw new ArgumentNullException(nameof(binding));
	/// <summary>获取按返回顺序声明的结果结构。</summary>
	public ResultSchema Schema { get; } = schema ?? throw new ArgumentNullException(nameof(schema));

	public bool Equals(DatasetDefinition? other) => other is not null &&
		this.Name == other.Name && this.Binding == other.Binding && this.Schema == other.Schema;
	public override bool Equals(object? obj) => obj is DatasetDefinition other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Name, this.Binding, this.Schema);
	public override string ToString() => $"{this.Name} ({this.Binding})";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(DatasetDefinition? left, DatasetDefinition? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(DatasetDefinition? left, DatasetDefinition? right) => !(left == right);
}
