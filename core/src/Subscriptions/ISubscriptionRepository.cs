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

using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Subscriptions.Scheduling;

namespace Zongsoft.Reporting.Subscriptions;

/// <summary>提供订阅触发时所需的当前状态。调度消息仅携带订阅键。</summary>
public interface ISubscriptionRepository
{
	/// <summary>在受信工作区范围内重新读取订阅。执行前须检查启用状态并复核订阅主体的当前权限。</summary>
	/// <param name="key">工作区和订阅组成的键。</param>
	/// <param name="cancellation">取消操作的令牌。</param>
	/// <returns>包含启用状态的当前订阅。订阅不存在或不在作用域内时返回 <c>null</c>。</returns>
	ValueTask<Trigger?> GetAsync(SubscriptionKey key, CancellationToken cancellation = default);

	#region 嵌套类型
	/// <summary>描述触发时读取的订阅状态。主体标识仅供受信宿主还原身份。</summary>
	public sealed class Trigger
	{
		/// <summary>构造订阅触发状态。</summary>
		/// <param name="key">工作区和订阅组成的键。</param>
		/// <param name="reportId">订阅的报表标识。</param>
		/// <param name="subjectId">执行订阅的有效主体标识。</param>
		/// <param name="enabled">订阅是否启用。</param>
		/// <param name="version">从一开始的订阅并发版本。</param>
		public Trigger(SubscriptionKey key, string reportId, string subjectId, bool enabled, long version)
		{
			ArgumentNullException.ThrowIfNull(key);
			key.Validate();
			ReportPublisher.ValidateIdentity(key.WorkspaceId, reportId);
			ArgumentException.ThrowIfNullOrWhiteSpace(subjectId);
			ArgumentOutOfRangeException.ThrowIfGreaterThan(subjectId.Length, 128, nameof(subjectId));
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);

			this.Key = key;
			this.ReportId = reportId;
			this.SubjectId = subjectId;
			this.Enabled = enabled;
			this.Version = version;
		}

		/// <summary>获取工作区和订阅组成的键。</summary>
		public SubscriptionKey Key { get; }
		/// <summary>获取订阅的报表标识。</summary>
		public string ReportId { get; }
		/// <summary>获取执行订阅的有效主体标识。</summary>
		public string SubjectId { get; }
		/// <summary>获取订阅是否启用。</summary>
		public bool Enabled { get; }
		/// <summary>获取订阅的并发版本。</summary>
		public long Version { get; }

		public override string ToString() => $"{this.Key}@{this.Version}";
	}
	#endregion
}
