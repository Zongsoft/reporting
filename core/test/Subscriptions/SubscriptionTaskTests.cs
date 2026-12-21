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

namespace Zongsoft.Reporting.Tests.Subscriptions;

public class SubscriptionTaskTests
{
	[Fact]
	public async Task InvalidOrCancelledSubscriptionsNeverReachTheScheduler()
	{
		var task = new SubscriptionTask();
		var key = new SubscriptionKey(Guid.NewGuid(), Guid.NewGuid());
		await Assert.ThrowsAsync<ArgumentException>(() => task.ScheduleAsync(new(Guid.Empty, key.SubscriptionId), "* * * * *", TimeZoneInfo.Utc, TestContext.Current.CancellationToken).AsTask());
		await Assert.ThrowsAsync<ArgumentException>(() => task.UnscheduleAsync(new(key.WorkspaceId, Guid.Empty), TestContext.Current.CancellationToken).AsTask());
		await Assert.ThrowsAsync<ArgumentException>(() => task.ScheduleAsync(key, " ", TimeZoneInfo.Utc, TestContext.Current.CancellationToken).AsTask());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.HandleAsync(key, new CancellationToken(true)).AsTask());
	}
}
