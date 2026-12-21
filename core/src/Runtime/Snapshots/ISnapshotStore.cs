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

namespace Zongsoft.Reporting.Runtime.Snapshots;

/// <summary>提供按完整候选键隔离的快照分片存储。业务可见性和回收资格由运行仓储核实。</summary>
public interface ISnapshotStore
{
	#region 常量定义
	/// <summary>一个候选的分片总数上限。</summary>
	public const int MAXIMUM_PARTS = 4096;
	/// <summary>单个分片的字节上限。</summary>
	public const int MAXIMUM_PART_LENGTH = 256 * 1024;
	#endregion

	#region 公共方法
	/// <summary>独占创建一份新候选，不允许覆盖已有候选。</summary>
	ValueTask<IWriter> CreateAsync(Key key, CancellationToken cancellation = default);

	/// <summary>打开一个独立的只读流，范围仅限指定分片。调用方负责关闭。</summary>
	ValueTask<Stream> OpenAsync(Key key, int part, CancellationToken cancellation = default);

	/// <summary>枚举指定工作区的候选键，包括尚未封存的候选。</summary>
	IAsyncEnumerable<Key> ScanAsync(Guid workspaceId, CancellationToken cancellation = default);

	/// <summary>幂等删除指定候选。调用方应事先核实回收资格并等待在途操作结束。</summary>
	ValueTask DeleteAsync(Key key, CancellationToken cancellation = default);
	#endregion

	#region 嵌套类型
	/// <summary>串行追加一份候选的分片。仅释放写端不会封存候选。</summary>
	public interface IWriter : IAsyncDisposable
	{
		/// <summary>写入从零开始连续编号的不可变分片。操作结束前借用内容，成功后允许重读。</summary>
		ValueTask WriteAsync(int part, ReadOnlyMemory<byte> content, CancellationToken cancellation = default);

		/// <summary>确认持久交付全部分片并停止追加。允许空候选。</summary>
		ValueTask SealAsync(CancellationToken cancellation = default);
	}

	/// <summary>标识一次取数尝试生成的一份候选快照，不包含租约或物理路径。</summary>
	public readonly struct Key : IEquatable<Key>
	{
		#region 构造函数
		/// <summary>使用工作区、运行、取数尝试序号和快照标识构造候选键。</summary>
		public Key(Guid workspaceId, Guid runId, int attempt, Guid snapshotId)
		{
			this.WorkspaceId = workspaceId;
			this.RunId = runId;
			this.Attempt = attempt;
			this.SnapshotId = snapshotId;
			this.Validate();
		}
		#endregion

		#region 公共属性
		/// <summary>获取工作区标识。</summary>
		public Guid WorkspaceId { get; }
		/// <summary>获取运行标识。</summary>
		public Guid RunId { get; }
		/// <summary>获取从一开始的取数尝试序号。</summary>
		public int Attempt { get; }
		/// <summary>获取快照标识。</summary>
		public Guid SnapshotId { get; }
		#endregion

		#region 公共方法
		/// <summary>检查候选键，拒绝未初始化的键。</summary>
		public void Validate()
		{
			if(this.WorkspaceId == Guid.Empty || this.RunId == Guid.Empty || this.SnapshotId == Guid.Empty)
				throw new ArgumentException(Properties.Resources.Snapshot_InvalidIdentifiers_Message);

			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.Attempt);
		}
		#endregion

		#region 重写方法
		public bool Equals(Key other) => this.WorkspaceId == other.WorkspaceId && this.RunId == other.RunId &&
			this.Attempt == other.Attempt && this.SnapshotId == other.SnapshotId;
		public override bool Equals(object? obj) => obj is Key other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.WorkspaceId, this.RunId, this.Attempt, this.SnapshotId);
		public override string ToString() => FormattableString.Invariant($"{this.WorkspaceId:N}/{this.RunId:N}-{this.Attempt}-{this.SnapshotId:N}");
		#endregion

		#region 符号重载
		/// <summary>判断两个候选键是否相等。</summary>
		public static bool operator ==(Key left, Key right) => left.Equals(right);
		/// <summary>判断两个候选键是否不同。</summary>
		public static bool operator !=(Key left, Key right) => !left.Equals(right);
		#endregion
	}
	#endregion
}
