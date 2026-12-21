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

namespace Zongsoft.Reporting.Definitions;

/// <summary>描述单个数据源上的表或视图、脚本或命令请求。</summary>
public abstract class QueryRequest : IEquatable<QueryRequest>
{
	private QueryRequest() { }

	#region 重写方法
	public abstract bool Equals(QueryRequest? other);
	public sealed override bool Equals(object? obj) => obj is QueryRequest other && this.Equals(other);
	public abstract override int GetHashCode();
	public abstract override string ToString();

	/// <summary>判断两个查询请求是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(QueryRequest? left, QueryRequest? right) => Equals(left, right);

	/// <summary>判断两个查询请求是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(QueryRequest? left, QueryRequest? right) => !(left == right);
	#endregion

	#region 嵌套类型
	/// <summary>按对象名读取表或视图。</summary>
	/// <param name="name">表或视图的名称。</param>
	/// <param name="schema">对象所属的数据库架构名，未指定时为 <c>null</c>。</param>
	public sealed class TableOrView(string name, string? schema = null) : QueryRequest
	{
		/// <summary>获取表或视图的名称。</summary>
		public string Name { get; } = DefinitionUtility.Name(name);
		/// <summary>获取对象所属的数据库架构名，未指定时为 <c>null</c>。</summary>
		public string? Schema { get; } = schema == null ? null : DefinitionUtility.Name(schema);

		public override bool Equals(QueryRequest? other) => other is TableOrView table &&
			this.Name == table.Name && this.Schema == table.Schema;
		public override int GetHashCode() => HashCode.Combine(this.Name, this.Schema);
		public override string ToString() => string.IsNullOrEmpty(this.Schema) ? this.Name : $"{this.Schema}.{this.Name}";
	}

	/// <summary>描述受管查询脚本。诊断文本仅标明脚本语言。</summary>
	/// <param name="language">脚本的语言标识。</param>
	/// <param name="text">未经参数替换的脚本正文。</param>
	public sealed class Script(string language, string text) : QueryRequest
	{
		/// <summary>获取脚本的语言标识。</summary>
		public string Language { get; } = DefinitionUtility.Name(language);
		/// <summary>获取未经参数替换的脚本正文。</summary>
		public string Text { get; } = DefinitionUtility.Text(text);

		public override bool Equals(QueryRequest? other) => other is Script script &&
			this.Language == script.Language && this.Text == script.Text;
		public override int GetHashCode() => HashCode.Combine(this.Language, this.Text);
		public override string ToString() => $"Script({this.Language})";
	}

	/// <summary>按已登记的命令名和结果序号选择结果。</summary>
	/// <param name="name">命令的逻辑名称。</param>
	/// <param name="resultIndex">从零开始的结果集序号。</param>
	public sealed class Command(string name, int resultIndex = 0) : QueryRequest
	{
		internal const int MAXIMUM_RESULT_INDEX = 1023;

		/// <summary>获取命令的逻辑名称。</summary>
		public string Name { get; } = DefinitionUtility.Reference(name);
		/// <summary>获取从零开始的结果集序号。</summary>
		public int ResultIndex { get; } = resultIndex is >= 0 and <= MAXIMUM_RESULT_INDEX ? resultIndex : throw new ArgumentOutOfRangeException(nameof(resultIndex));

		public override bool Equals(QueryRequest? other) => other is Command command &&
			this.Name == command.Name && this.ResultIndex == command.ResultIndex;
		public override int GetHashCode() => HashCode.Combine(this.Name, this.ResultIndex);
		public override string ToString() => $"{this.Name}[{this.ResultIndex}]";
	}
	#endregion
}
