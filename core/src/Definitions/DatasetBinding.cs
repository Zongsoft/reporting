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

namespace Zongsoft.Reporting.Definitions;

/// <summary>指定数据集使用本地查询、固定共享修订或宿主提供的结果。</summary>
public abstract class DatasetBinding : IEquatable<DatasetBinding>
{
	private DatasetBinding() { }

	#region 辅助方法
	internal ImmutableArray<QueryArgument> GetArguments() => this switch
	{
		Query query => query.Arguments,
		Shared shared => shared.Arguments,
		_ => [],
	};

	private static ImmutableArray<QueryArgument> CheckArguments(IEnumerable<QueryArgument>? arguments)
	{
		if(arguments is null or ImmutableArray<QueryArgument> { IsDefault: true })
			return [];

		var items = arguments.ToImmutableArray();

		if(items.IsEmpty)
			return [];

		var names = new HashSet<string>(items.Length, StringComparer.Ordinal);

		foreach(var argument in items)
		{
			ArgumentNullException.ThrowIfNull(argument);

			if(!names.Add(argument.Name))
				throw new ArgumentException(string.Format(Properties.Resources.Query_DuplicateArgument_Message, argument.Name), nameof(arguments));
		}

		return items;
	}

	private static int GetArgumentsHashCode(ImmutableArray<QueryArgument> arguments)
	{
		var hash = new HashCode();

		foreach(var argument in arguments)
			hash.Add(argument);

		return hash.ToHashCode();
	}
	#endregion

	#region 重写方法
	public abstract bool Equals(DatasetBinding? other);
	public sealed override bool Equals(object? obj) => obj is DatasetBinding other && this.Equals(other);
	public abstract override int GetHashCode();
	public abstract override string ToString();

	/// <summary>判断两个数据集绑定是否相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者相等时为 <c>true</c>。</returns>
	public static bool operator ==(DatasetBinding? left, DatasetBinding? right) => Equals(left, right);

	/// <summary>判断两个数据集绑定是否不相等。</summary>
	/// <param name="left">左侧实例。</param>
	/// <param name="right">右侧实例。</param>
	/// <returns>两者不相等时为 <c>true</c>。</returns>
	public static bool operator !=(DatasetBinding? left, DatasetBinding? right) => !(left == right);
	#endregion

	#region 嵌套类型
	/// <summary>声明针对单个数据源的查询。</summary>
	/// <param name="sourceName">报表内部引用的数据源名称。</param>
	/// <param name="request">要执行的查询请求。</param>
	/// <param name="arguments">从报表参数到查询入参的映射，构造时复制，省略或空序列表示不传入参。</param>
	public sealed class Query(string sourceName, QueryRequest request, IEnumerable<QueryArgument>? arguments = null) : DatasetBinding
	{
		/// <summary>获取报表内部引用的数据源名称。</summary>
		public string SourceName { get; } = DefinitionUtility.Name(sourceName);
		/// <summary>获取要执行的查询请求。</summary>
		public QueryRequest Request { get; } = request ?? throw new ArgumentNullException(nameof(request));
		/// <summary>获取从报表参数到查询入参的映射，构造时复制，省略或空序列表示不传入参。</summary>
		public ImmutableArray<QueryArgument> Arguments { get; } = CheckArguments(arguments);

		public override bool Equals(DatasetBinding? other) => other is Query query &&
			this.SourceName == query.SourceName && this.Request == query.Request && this.Arguments.SequenceEqual(query.Arguments);
		public override int GetHashCode() => HashCode.Combine(this.SourceName, this.Request, GetArgumentsHashCode(this.Arguments));
		public override string ToString() => $"{this.SourceName} / {this.Request}";
	}

	/// <summary>引用一个已发布的共享数据集修订。</summary>
	/// <param name="reference">共享数据集的逻辑引用。</param>
	/// <param name="revision">固定的共享修订号。</param>
	/// <param name="arguments">共享修订的公开入参与当前报表参数的映射。构造时复制，省略时为空。</param>
	public sealed class Shared(string reference, int revision, IEnumerable<QueryArgument>? arguments = null) : DatasetBinding
	{
		/// <summary>获取共享数据集的逻辑引用。</summary>
		public string Reference { get; } = DefinitionUtility.Reference(reference);
		/// <summary>获取固定的共享修订号。</summary>
		public int Revision { get; } = DefinitionUtility.Positive(revision);
		/// <summary>获取本次调用的公开入参映射。</summary>
		public ImmutableArray<QueryArgument> Arguments { get; } = CheckArguments(arguments);

		public override bool Equals(DatasetBinding? other) => other is Shared shared &&
			this.Reference == shared.Reference && this.Revision == shared.Revision && this.Arguments.SequenceEqual(shared.Arguments);
		public override int GetHashCode() => HashCode.Combine(this.Reference, this.Revision, GetArgumentsHashCode(this.Arguments));
		public override string ToString() => $"{this.Reference}@{this.Revision}";
	}

	/// <summary>绑定由可信宿主提供的结果。</summary>
	/// <param name="slot">接收结果的输入槽名。</param>
	public sealed class Supplied(string slot) : DatasetBinding
	{
		/// <summary>获取接收结果的输入槽名。</summary>
		public string Slot { get; } = DefinitionUtility.Name(slot);

		public override bool Equals(DatasetBinding? other) => other is Supplied supplied && this.Slot == supplied.Slot;
		public override int GetHashCode() => HashCode.Combine(this.Slot);
		public override string ToString() => $"[{this.Slot}]";
	}
	#endregion
}
