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

using Zongsoft.Reporting.Subscriptions.Scheduling;

namespace Zongsoft.Reporting.Subscriptions;

/// <summary>执行一次订阅。实现负责重新读取订阅、检查当前权限和防止重复交付。</summary>
public interface ISubscriptionExecutor
{
	ValueTask ExecuteAsync(SubscriptionKey key, CancellationToken cancellation = default);
}
