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

using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Storages.Snapshots;

partial class FileSnapshotStore
{
	private sealed class Writer(string directory) : ISnapshotStore.IWriter
	{
		#region 私有变量
		private readonly Lock _sync = new();
		private TaskCompletionSource? _drained;
		private int _next;
		private bool _writing;
		private bool _closed;
		#endregion

		#region 公共方法
		public async ValueTask WriteAsync(int part, ReadOnlyMemory<byte> content, CancellationToken cancellation = default)
		{
			lock(_sync)
			{
				if(_closed || _writing)
					throw new InvalidOperationException(Properties.Resources.Snapshot_Closed_Message);

				_writing = true;
			}

			bool success = false;

			try
			{
				cancellation.ThrowIfCancellationRequested();

				if(part != _next || part >= ISnapshotStore.MAXIMUM_PARTS || content.Length is 0 or > ISnapshotStore.MAXIMUM_PART_LENGTH)
					throw new InvalidDataException(Properties.Resources.Snapshot_Part_Message);

				await PutAsync(directory, GetName(part), content, cancellation);
				success = true;
			}
			finally
			{
				lock(_sync)
				{
					if(success)
						_next++;
					else
						_closed = true;

					_writing = false;
					_drained?.TrySetResult();
				}
			}
		}

		public ValueTask SealAsync(CancellationToken cancellation = default)
		{
			lock(_sync)
			{
				if(_closed || _writing)
					throw new InvalidOperationException(Properties.Resources.Snapshot_Closed_Message);

				_closed = true;
			}

			cancellation.ThrowIfCancellationRequested();
			return default;
		}

		public ValueTask DisposeAsync()
		{
			lock(_sync)
			{
				_closed = true;

				if(!_writing)
					return default;

				_drained ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
				return new(_drained.Task);
			}
		}
		#endregion
	}
}
