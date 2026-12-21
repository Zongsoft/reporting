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

using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Security;

/// <summary>按受信作用域读取资源操作绑定的外部策略引用。宿主须依据当前主体重新求值。</summary>
public interface IPolicyBindingRepository
{
	#region 仓储方法
	/// <summary>读取指定资源操作的当前策略绑定。调用方不能通过查询键切换主体或扩大工作区范围。</summary>
	/// <param name="key">工作区、资源及操作组成的绑定键。</param>
	/// <param name="cancellation">取消操作的令牌。</param>
	/// <returns>当前绑定。绑定不存在或不在作用域内时返回 <c>null</c>，不能据此授予权限。</returns>
	ValueTask<Binding?> GetAsync(Key key, CancellationToken cancellation = default);
	#endregion

	#region 嵌套类型
	/// <summary>标识工作区内特定资源的一项操作。资源和操作按序号区分大小写。</summary>
	public sealed class Key : IEquatable<Key>
	{
		#region 构造函数
		/// <summary>构造策略绑定键。</summary>
		/// <param name="workspaceId">资源所属的工作区标识。</param>
		/// <param name="resource">资源的限定引用。</param>
		/// <param name="action">资源的操作名。</param>
		public Key(Guid workspaceId, string resource, string action)
		{
			ArgumentOutOfRangeException.ThrowIfEqual(workspaceId, Guid.Empty);

			this.WorkspaceId = workspaceId;
			this.Resource = DefinitionUtility.Reference(resource);
			this.Action = DefinitionUtility.Name(action);
		}
		#endregion

		#region 公共属性
		/// <summary>获取资源所属的工作区标识。</summary>
		public Guid WorkspaceId { get; }
		/// <summary>获取资源的限定引用。</summary>
		public string Resource { get; }
		/// <summary>获取资源的操作名。</summary>
		public string Action { get; }
		#endregion

		#region 重写方法
		public bool Equals(Key? other) => other is not null &&
			this.WorkspaceId == other.WorkspaceId && this.Resource == other.Resource && this.Action == other.Action;
		public override bool Equals(object? obj) => obj is Key other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.Resource, this.Action);
		public override string ToString() => $"{this.WorkspaceId:N}/{this.Resource}#{this.Action}";

		/// <summary>判断两个绑定键是否相等。</summary>
		/// <param name="left">左侧绑定键。</param>
		/// <param name="right">右侧绑定键。</param>
		/// <returns>两者相等时为 <c>true</c>。</returns>
		public static bool operator ==(Key? left, Key? right) => Equals(left, right);

		/// <summary>判断两个绑定键是否不相等。</summary>
		/// <param name="left">左侧绑定键。</param>
		/// <param name="right">右侧绑定键。</param>
		/// <returns>两者不相等时为 <c>true</c>。</returns>
		public static bool operator !=(Key? left, Key? right) => !(left == right);
		#endregion
	}

	/// <summary>表示一项资源操作当前所用的外部策略引用及绑定版本。</summary>
	public sealed class Binding
	{
		/// <summary>构造策略绑定。</summary>
		/// <param name="key">资源操作的绑定键。</param>
		/// <param name="policy">外部策略引用。</param>
		/// <param name="version">从一开始的绑定并发版本。</param>
		public Binding(Key key, string policy, long version)
		{
			ArgumentNullException.ThrowIfNull(key);
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);

			this.Key = key;
			this.Policy = DefinitionUtility.Reference(policy);
			this.Version = version;
		}

		/// <summary>获取资源操作的绑定键。</summary>
		public Key Key { get; }
		/// <summary>获取由宿主解析的外部策略引用。</summary>
		public string Policy { get; }
		/// <summary>获取绑定的并发版本。策略本身的修订由外部授权服务管理。</summary>
		public long Version { get; }

		public override string ToString() => $"{this.Key}@{this.Version}";
	}
	#endregion
}
