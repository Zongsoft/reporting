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

using System.Buffers;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionWriter
{
	/// <summary>按实际提交的字节计量，只有完整编码成功后才向外部流传输。</summary>
	private sealed class Output : Stream
	{
		#region 私有变量
		private const int PAGE_SIZE = 16 * 1024;
		private readonly List<byte[]> _pages = [];
		private bool _discarded;
		#endregion

		#region 公共属性
		public int Written { get; private set; }
		public bool Overflow { get; private set; }
		public override bool CanWrite => true;
		public override bool CanSeek => false;
		public override bool CanRead => false;
		public override long Length => this.Written;
		public override long Position
		{
			get => this.Written;
			set => throw new NotSupportedException();
		}
		#endregion

		#region 公共方法
		public void Discard() => _discarded = true;
		public override void Flush() { }
		public override void WriteByte(byte value) => this.Write([value]);
		public override void Write(byte[] buffer, int offset, int count) => this.Write(buffer.AsSpan(offset, count));
		public override void Write(ReadOnlySpan<byte> buffer)
		{
			if(_discarded || this.Overflow)
				return;

			if(buffer.Length > DefinitionContract.MAXIMUM_BYTES - this.Written)
			{
				this.Overflow = true;
				return;
			}

			while(!buffer.IsEmpty)
			{
				int offset = this.Written % PAGE_SIZE;

				if(offset == 0)
					_pages.Add(ArrayPool<byte>.Shared.Rent(PAGE_SIZE));

				int count = Math.Min(buffer.Length, PAGE_SIZE - offset);
				buffer[..count].CopyTo(_pages[^1].AsSpan(offset));
				this.Written += count;
				buffer = buffer[count..];
			}
		}

		public async ValueTask TransferAsync(Stream output, CancellationToken cancellation)
		{
			if(_discarded || this.Overflow)
				throw new InvalidOperationException();

			int remaining = this.Written;

			foreach(var page in _pages)
			{
				cancellation.ThrowIfCancellationRequested();
				int count = Math.Min(PAGE_SIZE, remaining);
				await output.WriteAsync(page.AsMemory(0, count), cancellation);
				remaining -= count;
			}
		}

		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		#endregion

		#region 处置方法
		protected override void Dispose(bool disposing)
		{
			if(disposing)
			{
				_discarded = true;

				foreach(var page in _pages)
					ArrayPool<byte>.Shared.Return(page, true);

				_pages.Clear();
			}

			base.Dispose(disposing);
		}
		#endregion
	}
}
