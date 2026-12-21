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

using Zongsoft.Reporting.Rendering;

namespace Zongsoft.Reporting.Runtime;

/// <summary>描述宿主授予的当前输出租约。接管任务时必须更换租约标识。</summary>
/// <param name="id">本次领取的租约标识。</param>
/// <param name="request">租约对应的渲染请求。</param>
/// <param name="expiresAt">租约失效的时刻。</param>
public sealed class OutputLease(Guid id, RenderRequest request, DateTimeOffset expiresAt) : IEquatable<OutputLease>
{
	/// <summary>获取本次领取的租约标识。</summary>
	public Guid Id { get; } = id;
	/// <summary>获取租约对应的渲染请求。</summary>
	public RenderRequest Request { get; } = request;
	/// <summary>获取租约失效的时刻。</summary>
	public DateTimeOffset ExpiresAt { get; } = expiresAt;

	public bool Equals(OutputLease? other) => other is not null &&
		this.Id == other.Id && this.Request == other.Request && this.ExpiresAt == other.ExpiresAt;
	public override bool Equals(object? obj) => obj is OutputLease other && this.Equals(other);
	public override int GetHashCode() => HashCode.Combine(this.Id, this.Request, this.ExpiresAt);
	public override string ToString() => $"{this.Request} ({this.ExpiresAt:O})";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(OutputLease? left, OutputLease? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(OutputLease? left, OutputLease? right) => !(left == right);
}
