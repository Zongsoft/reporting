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

namespace Zongsoft.Reporting.Rendering;

/// <summary>指定消费结果记录或已排版页面的输出适配器。目标流由调用方管理。</summary>
/// <param name="format">输出格式标识。</param>
public abstract class ReportOutput(string format) : IEquatable<ReportOutput>
{
	#region 公共属性
	/// <summary>获取输出格式标识。</summary>
	public string Format { get; } = format;
	#endregion

	#region 重写方法
	public abstract bool Equals(ReportOutput? other);
	public sealed override bool Equals(object? obj) => obj is ReportOutput other && this.Equals(other);
	public abstract override int GetHashCode();
	public override string ToString() => $"{this.GetType().Name}({this.Format})";

	/// <summary>判断两个实例是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(ReportOutput? left, ReportOutput? right) => Equals(left, right);

	/// <summary>判断两个实例是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(ReportOutput? left, ReportOutput? right) => !(left == right);
	#endregion

	#region 嵌套类型
	/// <summary>将已授权的结果记录直接写入目标流。</summary>
	/// <param name="format">输出格式标识。</param>
	/// <param name="writeAsync">消费当前输入并写入目标流的异步委托。</param>
	public sealed class Records(string format, Func<RenderInput, Stream, CancellationToken, ValueTask> writeAsync) : ReportOutput(format)
	{
		/// <summary>获取消费当前输入并写入目标流的异步委托。</summary>
		public Func<RenderInput, Stream, CancellationToken, ValueTask> WriteAsync { get; } = writeAsync;

		public override bool Equals(ReportOutput? other) => other is Records records &&
			this.Format == records.Format && this.WriteAsync == records.WriteAsync;
		public override int GetHashCode() => HashCode.Combine(this.Format, this.WriteAsync);
	}

	/// <summary>将已排版的物理页写入目标流。</summary>
	/// <param name="format">输出格式标识。</param>
	/// <param name="writeAsync">枚举物理页并写入目标流的异步委托。</param>
	public sealed class Pages(string format, Func<IAsyncEnumerable<ReportPage>, Stream, CancellationToken, ValueTask> writeAsync) : ReportOutput(format)
	{
		/// <summary>获取枚举物理页并写入目标流的异步委托。</summary>
		public Func<IAsyncEnumerable<ReportPage>, Stream, CancellationToken, ValueTask> WriteAsync { get; } = writeAsync;

		public override bool Equals(ReportOutput? other) => other is Pages pages &&
			this.Format == pages.Format && this.WriteAsync == pages.WriteAsync;
		public override int GetHashCode() => HashCode.Combine(this.Format, this.WriteAsync);
	}
	#endregion
}
