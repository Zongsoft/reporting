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
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Common;

using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

/// <summary>从 UTF-8 文件读取报表定义并保留原始位置。</summary>
public static partial class ReportDefinitionReader
{
	#region 公共方法
	/// <summary>从当前位置读取，自动识别格式并保持输入流打开。</summary>
	public static ValueTask<Result> ReadAsync(Stream input, CancellationToken cancellation = default) => ReadCoreAsync(input, null, cancellation);

	/// <summary>从当前位置按指定格式读取，保持输入流打开。</summary>
	public static ValueTask<Result> ReadAsync(Stream input, ReportDefinitionFormat format, CancellationToken cancellation = default) =>
		ReadCoreAsync(input, format ?? throw new ArgumentNullException(nameof(format)), cancellation);

	/// <summary>打开一次报表描述的内容流，自动识别格式，读取后释放内容流。</summary>
	public static ValueTask<Result> ReadAsync(IReportDescriptor descriptor, CancellationToken cancellation = default) => ReadCoreAsync(descriptor, null, cancellation);

	/// <summary>打开一次报表描述的内容流，按指定格式读取后释放内容流。</summary>
	public static ValueTask<Result> ReadAsync(IReportDescriptor descriptor, ReportDefinitionFormat format, CancellationToken cancellation = default) =>
		ReadCoreAsync(descriptor, format ?? throw new ArgumentNullException(nameof(format)), cancellation);
	#endregion

	#region 私有方法
	private static async ValueTask<Result> ReadCoreAsync(IReportDescriptor descriptor, ReportDefinitionFormat? format, CancellationToken cancellation)
	{
		ArgumentNullException.ThrowIfNull(descriptor);
		cancellation.ThrowIfCancellationRequested();
		await using var input = await descriptor.OpenAsync(cancellation);
		return await ReadCoreAsync(input, format, cancellation);
	}

	internal static async ValueTask<Result> ReadVerifiedAsync(IReportDescriptor descriptor, Checksum digest, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		if(!ReportDefinitionFormat.TryGet(descriptor.Type, out var format))
			throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);

		await using var input = await descriptor.OpenAsync(cancellation);
		return await ReadCoreAsync(input, format, cancellation, digest);
	}

	private static async ValueTask<Result> ReadCoreAsync(Stream input, ReportDefinitionFormat? format, CancellationToken cancellation, Checksum? digest = null)
	{
		ArgumentNullException.ThrowIfNull(input);

		if(!input.CanRead)
			throw new ArgumentException(Properties.Resources.Input_NotReadable_Message, nameof(input));

		cancellation.ThrowIfCancellationRequested();
		const int LIMIT = DefinitionContract.MAXIMUM_BYTES;
		var buffer = ArrayPool<byte>.Shared.Rent(16384);

		try
		{
			int length = 0;

			while(true)
			{
				cancellation.ThrowIfCancellationRequested();

				if(length == buffer.Length && length < LIMIT)
				{
					var larger = ArrayPool<byte>.Shared.Rent(length * 2);
					buffer.CopyTo(larger, 0);
					ArrayPool<byte>.Shared.Return(buffer, true);
					buffer = larger;
				}

				// 恰好达到上限时只探测一个字节，避免为它再租用两倍大的数组。
				if(length == LIMIT)
				{
					if(await input.ReadAsync(new byte[1], cancellation) != 0)
						return new Result(Factory.FormatLimit(LIMIT));

					break;
				}

				int count = await input.ReadAsync(buffer.AsMemory(length, Math.Min(buffer.Length, LIMIT) - length), cancellation);

				if(count == 0)
					break;

				length += count;
			}

			cancellation.ThrowIfCancellationRequested();
			if(digest is { } expected && !expected.Verify(buffer.AsSpan(0, length)))
				throw new InvalidDataException(Properties.Resources.Catalog_InvalidContent_Message);

			return new Context(cancellation).Read(buffer, length, format);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer, true);
		}
	}
	#endregion

	#region 嵌套类型
	/// <summary>表示原始报表文件中的一个位置。</summary>
	public readonly struct Location
	{
		internal Location(string path, int line, int column, long? offset, bool approximate)
		{
			this.Path = path;
			this.LineNumber = line;
			this.ColumnNumber = column;
			this.ByteOffset = offset;
			this.IsApproximate = approximate;
		}

		/// <summary>获取 JSON Pointer 或 XML 元素、属性与正文路径。</summary>
		public string Path { get; }
		/// <summary>获取从一开始的行号。</summary>
		public int LineNumber { get; }
		/// <summary>获取从一开始的 UTF-16 列号。</summary>
		public int ColumnNumber { get; }
		/// <summary>获取从零开始、包含字节序标记的相对字节偏移。</summary>
		public long? ByteOffset { get; }
		/// <summary>获取是否定位到邻近节点。</summary>
		public bool IsApproximate { get; }

		public override string ToString() => $"{this.Path} ({this.LineNumber},{this.ColumnNumber})";
	}

	/// <summary>表示单次读取的结果。只有完整构造成功时才提供报表定义。</summary>
	public sealed class Result
	{
		#region 成员字段
		private readonly SourceMap? _map;
		private readonly Issue[] _issues;
		#endregion

		#region 构造函数
		internal Result(ReportDiagnostic error) : this(null, null, null, null, [new Issue(error)]) { }

		internal Result(ReportDefinition? definition, ReportDefinitionFormat? format, Version? version, SourceMap? map, Issue[] issues)
		{
			this.Definition = definition;
			this.Format = format;
			this.Version = version;
			this.Diagnostics = [.. issues.Select(issue => issue.Diagnostic)];
			_map = map;
			_issues = issues;
		}
		#endregion

		#region 公共属性
		/// <summary>获取本次读取是否已构造完整定义。</summary>
		[MemberNotNullWhen(true, nameof(Definition))]
		public bool Succeeded => this.Definition != null;
		/// <summary>获取成功构造的不可变定义。</summary>
		public ReportDefinition? Definition { get; }
		/// <summary>获取由内容识别出的实际格式，无法确定时为空。</summary>
		public ReportDefinitionFormat? Format { get; }
		/// <summary>获取文档声明的有效版本，包含已识别但不支持的版本。</summary>
		public Version? Version { get; }
		/// <summary>获取本次读取与构造产生的诊断。</summary>
		public ImmutableArray<ReportDiagnostic> Diagnostics { get; }
		#endregion

		#region 公共方法
		/// <summary>按实际存在且无歧义的模型路径查找位置。空路径指向文档根。</summary>
		public bool TryGetLocation(string path, out Location location)
		{
			ArgumentNullException.ThrowIfNull(path);
			location = default;
			return _map != null && _map.TryGet(path, out location);
		}

		/// <summary>查找本次读取产生的诊断的主位置。</summary>
		public bool TryGetLocation(ReportDiagnostic diagnostic, out Location location) => this.Find(diagnostic, false, out location);

		/// <summary>查找本次读取产生的诊断的关联位置。</summary>
		public bool TryGetRelatedLocation(ReportDiagnostic diagnostic, out Location location) => this.Find(diagnostic, true, out location);
		#endregion

		#region 私有方法
		private bool Find(ReportDiagnostic diagnostic, bool related, out Location location)
		{
			ArgumentNullException.ThrowIfNull(diagnostic);

			foreach(var issue in _issues)
			{
				if(ReferenceEquals(issue.Diagnostic, diagnostic) && (related ? issue.Related : issue.Primary) is Location found)
				{
					location = found;
					return true;
				}
			}

			location = default;
			return false;
		}
		#endregion
	}

	internal readonly struct Issue(ReportDiagnostic diagnostic, Location? primary = null, Location? related = null)
	{
		public ReportDiagnostic Diagnostic { get; } = diagnostic;
		public Location? Primary { get; } = primary;
		public Location? Related { get; } = related;
	}
	#endregion
}
