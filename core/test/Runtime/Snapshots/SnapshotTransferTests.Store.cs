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

using System.Runtime.InteropServices;

using Zongsoft.Reporting.Runtime.Snapshots;

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

partial class SnapshotTransferTests
{
	private sealed class Store : ISnapshotStore, ISnapshotStore.IWriter
	{
		#region 公共属性
		public ISnapshotStore.Key Key { get; } = new(Guid.NewGuid(), Guid.NewGuid(), 2, Guid.NewGuid());
		public List<byte[]> Items { get; } = [];
		public int Creates { get; private set; }
		public int Attempts { get; private set; }
		public int Seals { get; private set; }
		public int Disposals { get; private set; }
		public Exception? SealError { get; init; }
		public Exception? DisposeError { get; init; }
		public int Offset { get; private set; }
		public int Capacity { get; private set; }
		public int Opens { get; private set; }
		public int Closes { get; private set; }
		public int BytesRead { get; private set; }
		public Task? Writing { get; init; }
		public Task? Reading { get; set; }
		public Exception? CloseError { get; init; }
		#endregion

		#region 存储方法
		public async ValueTask WriteAsync(int part, ReadOnlyMemory<byte> content, CancellationToken cancellation = default)
		{
			this.Attempts++;
			Assert.Equal(this.Items.Count, part);
			Assert.True(MemoryMarshal.TryGetArray(content, out var segment));
			this.Offset = segment.Offset;
			this.Capacity = segment.Array!.Length;

			if(this.Writing != null)
				await this.Writing;

			// 模拟取消通知到达后仍可能完成的物理写入。
			this.Items.Add(content.ToArray());
		}

		public ValueTask<Stream> OpenAsync(ISnapshotStore.Key key, int part, CancellationToken cancellation = default)
		{
			Assert.Equal(this.Key, key);
			this.Opens++;
			return ValueTask.FromResult<Stream>(new Input(this, this.Items[part]));
		}

		public ValueTask<ISnapshotStore.IWriter> CreateAsync(ISnapshotStore.Key key, CancellationToken cancellation = default)
		{
			Assert.Equal(this.Key, key);
			this.Creates++;
			return ValueTask.FromResult<ISnapshotStore.IWriter>(this);
		}

		public IAsyncEnumerable<ISnapshotStore.Key> ScanAsync(Guid workspaceId, CancellationToken cancellation = default) => throw new NotSupportedException();
		public ValueTask DeleteAsync(ISnapshotStore.Key key, CancellationToken cancellation = default) => throw new NotSupportedException();

		public ValueTask SealAsync(CancellationToken cancellation = default)
		{
			this.Seals++;
			return this.SealError == null ? default : ValueTask.FromException(this.SealError);
		}

		public ValueTask DisposeAsync()
		{
			this.Disposals++;
			return this.DisposeError == null ? default : ValueTask.FromException(this.DisposeError);
		}
		#endregion

		#region 读取流
		private sealed class Input(Store store, byte[] data) : MemoryStream(data, false)
		{
			public override bool CanSeek => false;
			public override long Length => throw new NotSupportedException();
			public override long Position
			{
				get => throw new NotSupportedException();
				set => throw new NotSupportedException();
			}

			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

			public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellation = default)
			{
				if(store.Reading != null)
					await store.Reading;

				cancellation.ThrowIfCancellationRequested();
				int count = await base.ReadAsync(buffer[..Math.Min(buffer.Length, 37)], cancellation);
				store.BytesRead += count;
				return count;
			}

			public override async ValueTask DisposeAsync()
			{
				store.Closes++;
				await base.DisposeAsync();

				if(store.CloseError != null)
					throw store.CloseError;
			}
		}
		#endregion
	}
}
