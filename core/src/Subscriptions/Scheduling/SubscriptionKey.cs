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

namespace Zongsoft.Reporting.Subscriptions.Scheduling;

/// <summary>标识调度器中的工作区和报表订阅。执行时重新解析定义和授权。</summary>
/// <param name="workspaceId">订阅所属的工作区标识。</param>
/// <param name="subscriptionId">订阅标识。</param>
public sealed class SubscriptionKey(Guid workspaceId, Guid subscriptionId) : IEquatable<SubscriptionKey>
{
	/// <summary>获取订阅所属的工作区标识。</summary>
	public Guid WorkspaceId { get; } = workspaceId;
	/// <summary>获取订阅标识。</summary>
	public Guid SubscriptionId { get; } = subscriptionId;

	internal string Identifier => $"reporting:subscription:{this.WorkspaceId:N}:{this.SubscriptionId:N}";

	internal void Validate()
	{
		if(this.WorkspaceId == Guid.Empty || this.SubscriptionId == Guid.Empty)
			throw new ArgumentException(Properties.Resources.Subscription_InvalidKey_Message);
	}

	public bool Equals(SubscriptionKey? other) => other is not null &&
		this.WorkspaceId == other.WorkspaceId && this.SubscriptionId == other.SubscriptionId;
	public override bool Equals(object? obj) => obj is SubscriptionKey other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.SubscriptionId);
	public override string ToString() => this.Identifier;

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(SubscriptionKey? left, SubscriptionKey? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(SubscriptionKey? left, SubscriptionKey? right) => !(left == right);
}
