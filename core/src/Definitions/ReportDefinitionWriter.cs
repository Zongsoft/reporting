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

using System.Collections.Immutable;

using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

/// <summary>以明确指定的文件格式写出一份不可变的报表定义。</summary>
public static partial class ReportDefinitionWriter
{
	#region 公共方法
	/// <summary>在内存中完成格式检查与编码，然后从目标流当前位置开始写入，不关闭目标流。</summary>
	/// <param name="output">可写入的目标流。</param>
	/// <param name="definition">待保存的定义。</param>
	/// <param name="format">目标格式。</param>
	/// <param name="cancellation">取消标记。</param>
	/// <returns>格式检查失败时不写入目标流。传输期间的异常或取消可能保留部分内容。</returns>
	public static async ValueTask<Result> WriteAsync(Stream output, ReportDefinition definition, ReportDefinitionFormat format, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(output);
		ArgumentNullException.ThrowIfNull(definition);
		ArgumentNullException.ThrowIfNull(format);

		if(!output.CanWrite)
			throw new ArgumentException(Properties.Resources.Output_NotWritable_Message, nameof(output));

		cancellation.ThrowIfCancellationRequested();

		if(definition.Version != ReportDefinition.CurrentVersion)
			return new Result(Factory.FormatVersionUnsupported(definition.Version, ReportDefinition.CurrentVersion));

		using var buffer = new Output();
		var error = Prepare(buffer, definition, format, cancellation);

		if(error != null)
			return new Result(error);

		cancellation.ThrowIfCancellationRequested();
		await buffer.TransferAsync(output, cancellation);
		return new Result(buffer.Written);
	}
	#endregion

	#region 私有方法
	private static ReportDiagnostic? Prepare(Output buffer, ReportDefinition definition, ReportDefinitionFormat format, CancellationToken cancellation)
	{
		using(Emitter emitter = format == ReportDefinitionFormat.Json ? new Json(buffer) : new Xml(buffer))
		{
			var context = new Context(emitter, cancellation);

			if(!context.WriteReport(definition))
			{
				buffer.Discard();
				return context.Error;
			}
		}

		buffer.WriteByte((byte)'\n');
		return buffer.Overflow ? Factory.FormatLimit(DefinitionContract.MAXIMUM_BYTES) : null;
	}
	#endregion

	#region 嵌套类型
	/// <summary>表示一次报表定义文件的写出结果。</summary>
	public sealed class Result
	{
		internal Result(long written)
		{
			this.BytesWritten = written;
			this.Diagnostics = [];
		}

		internal Result(ReportDiagnostic error) => this.Diagnostics = [error];

		/// <summary>获取是否已将完整的文件交付给目标流。</summary>
		public bool Succeeded => !ReportDiagnostic.HasErrors(this.Diagnostics);
		/// <summary>获取写入的 UTF-8 字节数。</summary>
		public long BytesWritten { get; }
		/// <summary>获取写出前的格式诊断。</summary>
		public ImmutableArray<ReportDiagnostic> Diagnostics { get; }
	}
	#endregion
}
