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

namespace Zongsoft.Reporting.Data;

partial class DatasetExecutor
{
	/// <summary>单次执行或输出内共享的工作额度。先预留再分配，额度不足时不等待其他读写操作。</summary>
	internal sealed class Budget
	{
		#region 私有变量
		private readonly Lock _sync = new();
		private readonly long _limit;
		private long _available;
		#endregion

		#region 构造函数
		internal Budget(long limit)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(limit);
			_limit = _available = limit;
		}
		#endregion

		#region 内部方法
		internal long Available
		{
			get
			{
				lock(_sync)
					return _available;
			}
		}

		internal bool TryReserve(long size)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(size);

			lock(_sync)
			{
				if(size > _available)
					return false;

				_available -= size;
				return true;
			}
		}

		internal void Release(long size)
		{
			ArgumentOutOfRangeException.ThrowIfNegative(size);

			lock(_sync)
			{
				ArgumentOutOfRangeException.ThrowIfGreaterThan(size, _limit - _available);
				_available += size;
			}
		}

		/// <summary>仅在预留失败时返回空引用。分配异常须撤销预留并交由调用者处理。</summary>
		internal byte[]? TryAllocate(int size)
		{
			if(!this.TryReserve(size))
				return null;

			try
			{
				return new byte[size];
			}
			catch
			{
				this.Release(size);
				throw;
			}
		}
		#endregion
	}
}
