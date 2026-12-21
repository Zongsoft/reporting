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

/// <summary>以逻辑引用和固定修订号标识一份外部声明。</summary>
/// <param name="reference">不区分物理环境的逻辑引用。</param>
/// <param name="revision">正整数修订号。</param>
public sealed class RevisionReference(string reference, int revision) : IEquatable<RevisionReference>
{
	/// <summary>获取逻辑引用。</summary>
	public string Reference { get; } = DefinitionUtility.Reference(reference);
	/// <summary>获取固定修订号。</summary>
	public int Revision { get; } = DefinitionUtility.Positive(revision);

	public bool Equals(RevisionReference? other) => other != null && this.Reference == other.Reference && this.Revision == other.Revision;
	public override bool Equals(object? obj) => obj is RevisionReference other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Reference, this.Revision);
	public override string ToString() => $"{this.Reference}@{this.Revision}";

	/// <summary>比较两个修订引用是否相等。</summary>
	/// <param name="left">左侧引用。</param>
	/// <param name="right">右侧引用。</param>
	/// <returns>两者相等时为真。</returns>
	public static bool operator ==(RevisionReference? left, RevisionReference? right) => Equals(left, right);

	/// <summary>比较两个修订引用是否不同。</summary>
	/// <param name="left">左侧引用。</param>
	/// <param name="right">右侧引用。</param>
	/// <returns>两者不等时为真。</returns>
	public static bool operator !=(RevisionReference? left, RevisionReference? right) => !(left == right);
}
