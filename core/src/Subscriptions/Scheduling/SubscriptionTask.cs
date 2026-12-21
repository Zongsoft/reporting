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

using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Services;
using Zongsoft.Components;
using Zongsoft.Scheduling;
using Zongsoft.Collections;
using Zongsoft.Configuration;

using Zongsoft.Reporting.Subscriptions;

namespace Zongsoft.Reporting.Subscriptions.Scheduling;

/// <summary>调度报表订阅，并在任务触发时通过独立的服务作用域解析执行器。</summary>
public sealed class SubscriptionTask : HandlerBase<SubscriptionKey>, ISchedulable
{
	#region 公共属性
	public string Name => "ReportSubscription";
	public string Title => Properties.Resources.Subscription_Title;
	public string Description => Properties.Resources.Subscription_Description;
	public ISettings Settings => new Settings(this.Name, "Driver=Cron");
	#endregion

	#region 公共方法
	/// <summary>按指定的时区和周期登记订阅任务。</summary>
	/// <param name="key">工作区和订阅标识。</param>
	/// <param name="expression">调度所用的 Cron 表达式。</param>
	/// <param name="timezone">解释调度表达式的时区。</param>
	/// <param name="cancellation">取消本次登记的信号。</param>
	/// <returns>调度器返回的任务凭据。</returns>
	public ValueTask<IJobTicket> ScheduleAsync(SubscriptionKey key, string expression, TimeZoneInfo timezone, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(key);
		key.Validate();
		ArgumentException.ThrowIfNullOrWhiteSpace(expression);
		ArgumentNullException.ThrowIfNull(timezone);
		cancellation.ThrowIfCancellationRequested();

		var options = new SchedulerOptions.Cron(key.Identifier, expression, timezone);
		return Scheduler.GetScheduler(options).ScheduleAsync(this.Name, key, options, cancellation);
	}

	/// <summary>撤销指定工作区内的订阅调度。</summary>
	/// <param name="key">工作区和订阅标识。</param>
	/// <param name="cancellation">取消本次操作的信号。</param>
	/// <returns>调度器成功撤销任务时为 <c>true</c>。</returns>
	public ValueTask<bool> UnscheduleAsync(SubscriptionKey key, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(key);
		key.Validate();
		cancellation.ThrowIfCancellationRequested();

		return ApplicationContext.Current.Services.GetRequiredService<IScheduler<SchedulerOptions.Cron>>()
			.UnscheduleAsync(key.Identifier, cancellation);
	}
	#endregion

	#region 重写方法
	protected override async ValueTask OnHandleAsync(SubscriptionKey argument, Parameters parameters, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(argument);
		argument.Validate();
		cancellation.ThrowIfCancellationRequested();

		// A missing executor must fail the job instead of acknowledging an undelivered subscription.
		await using var scope = ApplicationContext.Current.Services.CreateAsyncScope();
		await scope.ServiceProvider.GetRequiredService<ISubscriptionExecutor>().ExecuteAsync(argument, cancellation);
	}
	#endregion
}
