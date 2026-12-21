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

namespace Zongsoft.Reporting.Subscriptions.Channels;

/// <summary>描述向单个收件人的投递。重试沿用投递标识，领取时仍须复核权限。</summary>
/// <param name="workspaceId">订阅所属的工作区标识。</param>
/// <param name="subscriptionId">订阅标识。</param>
/// <param name="deliveryId">本次投递的标识。</param>
/// <param name="outputId">供领取的输出标识。</param>
/// <param name="recipient">通道识别的收件人。</param>
public sealed class SubscriptionDelivery(Guid workspaceId, Guid subscriptionId, Guid deliveryId, Guid outputId, string recipient) :
	IEquatable<SubscriptionDelivery>
{
	#region 公共属性
	/// <summary>获取订阅所属的工作区标识。</summary>
	public Guid WorkspaceId { get; } = workspaceId;
	/// <summary>获取订阅标识。</summary>
	public Guid SubscriptionId { get; } = subscriptionId;
	/// <summary>获取本次投递的标识。</summary>
	public Guid DeliveryId { get; } = deliveryId;
	/// <summary>获取供领取的输出标识。</summary>
	public Guid OutputId { get; } = outputId;
	/// <summary>获取通道识别的收件人。</summary>
	public string Recipient { get; } = recipient;
	#endregion

	#region 重写方法
	public bool Equals(SubscriptionDelivery? other) => other is not null &&
		this.WorkspaceId == other.WorkspaceId && this.SubscriptionId == other.SubscriptionId &&
		this.DeliveryId == other.DeliveryId && this.OutputId == other.OutputId && this.Recipient == other.Recipient;
	public override bool Equals(object? obj) => obj is SubscriptionDelivery other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.SubscriptionId, this.DeliveryId, this.OutputId, this.Recipient);
	public override string ToString() => $"{this.SubscriptionId:N}/{this.DeliveryId:N}";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(SubscriptionDelivery? left, SubscriptionDelivery? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(SubscriptionDelivery? left, SubscriptionDelivery? right) => !(left == right);
	#endregion
}
