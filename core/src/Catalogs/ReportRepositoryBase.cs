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

using Zongsoft.Common;
using Zongsoft.Reporting.Definitions;

using static Zongsoft.Reporting.Catalogs.ReportPublisher;

namespace Zongsoft.Reporting.Catalogs;

/// <summary>共享目录身份、原始字节读取与写入前置检查。存储实现负责在工作单元内再次核对版本。</summary>
public abstract class ReportRepositoryBase : IReportRepository
{
	#region 公共成员
	/// <inheritdoc/>
	public abstract IReportRepository.Capabilities Features { get; }

	/// <inheritdoc/>
	public abstract ValueTask<IReportRepository.IDraft?> GetDraftAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default);

	/// <inheritdoc/>
	public abstract ValueTask<IReportRepository.IPublication?> GetPublicationAsync(Guid workspaceId, string reportId, CancellationToken cancellation = default);

	/// <inheritdoc/>
	public abstract ValueTask<Receipt?> FindAsync(Request request, CancellationToken cancellation = default);

	/// <inheritdoc/>
	public async ValueTask<State> SaveAsync(Guid workspaceId, string reportId, long expectedDraftVersion, IReportDescriptor source,
		CancellationToken cancellation = default)
	{
		ValidateIdentity(workspaceId, reportId);
		ArgumentOutOfRangeException.ThrowIfNegative(expectedDraftVersion);
		ArgumentNullException.ThrowIfNull(source);
		cancellation.ThrowIfCancellationRequested();

		var current = await this.GetDraftAsync(workspaceId, reportId, cancellation);
		if((current?.State.DraftVersion ?? 0) != expectedDraftVersion)
			throw Conflict("ReportDraftChanged");

		// 调用方的来源可能重入或阻塞。完整读取并关闭之后才允许打开写事务。
		var draft = await Document.ReadAsync(source, cancellation);
		cancellation.ThrowIfCancellationRequested();
		return await this.OnSaveAsync(workspaceId, reportId, expectedDraftVersion, draft, cancellation);
	}

	/// <inheritdoc/>
	public ValueTask<Receipt> CommitAsync(Change change, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(change);
		if(!ReferenceEquals(change.Repository, this))
			throw new UnauthorizedAccessException(string.Format(Properties.Resources.Catalog_Conflict_Message, "ReportAccessDenied"));

		cancellation.ThrowIfCancellationRequested();
		return this.OnCommitAsync(change, cancellation);
	}
	#endregion

	#region 写入边界
	/// <summary>在短事务或锁内比较草稿版本并写入原件，返回同一次写入观察到的目录状态。</summary>
	protected abstract ValueTask<State> OnSaveAsync(Guid workspaceId, string reportId, long expectedDraftVersion, Document draft, CancellationToken cancellation);

	/// <summary>在同一个工作单元中复查原操作与发布条件，原子替换发布稿和依赖，登记回执。</summary>
	protected abstract ValueTask<Receipt> OnCommitAsync(Change change, CancellationToken cancellation);

	/// <summary>在写入保护下复核当前草稿、原发布序号和待发布清单。调用前须先查找原操作回执。</summary>
	protected static void ValidatePublication(State? current, Change change)
	{
		var expected = change.Request.Expected;
		var manifest = change.Manifest;

		if(current == null || !current.HasSameDraft(expected))
			throw Conflict("ReportDraftChanged");
		if(current.PublicationVersion != expected.PublicationVersion)
			throw Conflict("ReportPublicationChanged");
		if(manifest.WorkspaceId != expected.WorkspaceId || manifest.ReportId != expected.ReportId ||
			manifest.PublicationVersion != checked(expected.PublicationVersion + 1) || manifest.DefinitionDigest != current.DraftDigest)
			throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);
	}

	/// <summary>检查工作区与报表标识，不转换大小写或修剪标识。</summary>
	protected static void ValidateIdentity(Guid workspaceId, string reportId) => ReportPublisher.ValidateIdentity(workspaceId, reportId);

	/// <summary>检查宿主绑定的操作者标识。</summary>
	protected internal static void ValidateActor(string actorId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

		if(actorId.Length > 128 || char.IsWhiteSpace(actorId[0]) || char.IsWhiteSpace(actorId[^1]) || !IsValidActor(actorId))
			throw new ArgumentException(Properties.Resources.Catalog_InvalidActor_Message, nameof(actorId));
	}

	private static bool IsValidActor(string actorId)
	{
		for(int i = 0; i < actorId.Length; i++)
		{
			if(char.IsControl(actorId[i]))
				return false;

			// 孤立的代理项经过数据库字符编码时可能替换成同一个字符。
			if(char.IsSurrogate(actorId[i]))
			{
				if(!char.IsSurrogatePair(actorId, i))
					return false;

				i++;
			}
		}

		return true;
	}

	/// <summary>生成具有稳定原因码的目录冲突。</summary>
	protected static OperationException Conflict(string reason) => ReportPublisher.Conflict(reason);
	#endregion

	#region 原始正文
	/// <summary>完成长度、格式和摘要检查的草稿原件。</summary>
	protected sealed class Document
	{
		private readonly byte[] _content;

		private Document(byte[] content, string format)
		{
			_content = content;
			this.Format = format;
			this.Digest = Checksum.Compute("SHA256", content);
		}

		/// <summary>获取由正文识别出的格式。</summary>
		public string Format { get; }
		/// <summary>获取原始字节的 SHA256。</summary>
		public Checksum Digest { get; }
		/// <summary>获取本次保存的原始字节。</summary>
		public ReadOnlyMemory<byte> Content => _content;

		internal Stream Open(Checksum digest, CancellationToken cancellation)
		{
			if(!digest.Verify(_content))
				throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);

			cancellation.ThrowIfCancellationRequested();
			return new MemoryStream((byte[])_content.Clone(), false);
		}

		internal static async ValueTask<Document> ReadAsync(IReportDescriptor source, CancellationToken cancellation)
		{
			using var content = new MemoryStream();

			await using(var input = await source.OpenAsync(cancellation))
			{
				if(input == null || !input.CanRead)
					throw new ArgumentException(Properties.Resources.Input_NotReadable_Message, nameof(source));

				await CopyAsync(input, content, cancellation);
			}

			// 普通描述符的名称和类型仅供提示。保留原始字节，完整的声明与依赖校验在发布时进行。
			content.Position = 0;
			var result = await ReportDefinitionReader.ReadAsync(content, cancellation);

			if(result.Format == null || result.Version != null && result.Version != ReportDefinition.CurrentVersion)
				throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);

			return new Document(content.ToArray(), result.Format.Extension[1..]);
		}

		private static async ValueTask CopyAsync(Stream input, MemoryStream output, CancellationToken cancellation)
		{
			var buffer = ArrayPool<byte>.Shared.Rent(16384);

			try
			{
				int remaining = DefinitionContract.MAXIMUM_BYTES;

				while(true)
				{
					cancellation.ThrowIfCancellationRequested();
					int count = await input.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining + 1)), cancellation);

					if(count == 0)
						break;

					if(count > remaining)
						throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);

					output.Write(buffer, 0, count);
					remaining -= count;
				}
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(buffer, true);
			}
		}
	}
	#endregion
}
