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

/// <summary>将已授权产物的领取信息投递给单个收件人。重试时沿用原投递标识。</summary>
public interface ISubscriptionChannel
{
	/// <summary>获取投递通道名称。</summary>
	string Name { get; }

	/// <summary>向指定收件人投递领取信息。</summary>
	/// <param name="delivery">携带投递标识和目标收件人的请求。</param>
	/// <param name="cancellation">取消本次投递的信号。</param>
	/// <returns>表示本次投递操作的异步任务。</returns>
	ValueTask DeliverAsync(SubscriptionDelivery delivery, CancellationToken cancellation = default);
}
