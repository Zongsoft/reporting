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
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Runtime;

/// <summary>描述一份命名结果的字段结构和已核实的总行数。</summary>
public sealed class SnapshotResult : IEquatable<SnapshotResult>
{
	#region 构造函数
	/// <summary>根据报表内的结果名称、字段结构和总行数构建结果描述。</summary>
	public SnapshotResult(string name, ResultSchema schema, long rowCount)
	{
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentOutOfRangeException.ThrowIfNegative(rowCount);

		this.Name = DefinitionUtility.Name(name);
		this.Schema = schema;
		this.RowCount = rowCount;
	}
	#endregion

	#region 公共属性
	/// <summary>获取区分大小写的报表内结果名称。</summary>
	public string Name { get; }
	/// <summary>获取结果的有序字段结构。</summary>
	public ResultSchema Schema { get; }
	/// <summary>获取结果的总行数。</summary>
	public long RowCount { get; }
	#endregion

	#region 重写方法
	public bool Equals(SnapshotResult? other) => ReferenceEquals(this, other) || other is not null &&
		this.Name == other.Name && this.Schema == other.Schema && this.RowCount == other.RowCount;

	public override bool Equals(object? obj) => obj is SnapshotResult other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Name, this.Schema, this.RowCount);
	public override string ToString() => $"{this.Name}[{this.RowCount}]";
	#endregion

	#region 符号重载
	/// <summary>判断两份结果描述是否相等。</summary>
	public static bool operator ==(SnapshotResult? left, SnapshotResult? right) => Equals(left, right);
	/// <summary>判断两份结果描述是否不同。</summary>
	public static bool operator !=(SnapshotResult? left, SnapshotResult? right) => !(left == right);
	#endregion
}
