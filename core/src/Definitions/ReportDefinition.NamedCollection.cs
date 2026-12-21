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

using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinition
{
	/// <summary>按声明顺序保存节点，支持按区分大小写的名称或从零开始的位置读取。</summary>
	/// <typeparam name="T">不可变的命名节点类型。</typeparam>
	public sealed class NamedCollection<T> : IReadOnlyList<T> where T : class
	{
		#region 私有变量
		private readonly ImmutableArray<T> _items;
		private readonly Dictionary<string, int> _indices;
		#endregion

		#region 构造函数
		internal NamedCollection(IEnumerable<T> items, Func<T, string> getName)
		{
			_items = items.ToImmutableArray();
			_indices = new(_items.Length, StringComparer.Ordinal);

			for(int i = 0; i < _items.Length; i++)
			{
				if(!_indices.TryAdd(getName(_items[i]), i))
					throw new ArgumentException(Properties.Resources.Definition_Duplicate_Message, nameof(items));
			}
		}
		#endregion

		#region 公共属性
		/// <summary>获取集合中节点的数量。</summary>
		public int Count => _items.Length;
		/// <summary>获取指定位置的节点。</summary>
		/// <param name="index">从零开始的位置。</param>
		public T this[int index] => _items[index];
		/// <summary>获取指定名称的节点。名称不存在时抛出 <see cref="KeyNotFoundException"/>。</summary>
		/// <param name="name">节点名称。</param>
		public T this[string name] => _items[_indices[name]];
		#endregion

		#region 公共方法
		/// <summary>查找节点在当前集合中的位置。</summary>
		/// <param name="name">节点名称。</param>
		/// <returns>从零开始的位置，未找到时为 -1。</returns>
		public int IndexOf(string name) => _indices.GetValueOrDefault(name, -1);

		/// <summary>尝试按名称读取节点。</summary>
		/// <param name="name">节点名称。</param>
		/// <param name="item">找到的节点。</param>
		/// <returns>存在该名称时为真。</returns>
		public bool TryGetValue(string name, [NotNullWhen(true)] out T? item)
		{
			item = _indices.TryGetValue(name, out var index) ? _items[index] : null;
			return item != null;
		}
		#endregion

		#region 内部方法
		internal ReadOnlySpan<T> AsSpan() => _items.AsSpan();
		#endregion

		#region 枚举方法
		/// <summary>按声明顺序枚举节点。</summary>
		/// <returns>当前集合的枚举器。</returns>
		public ImmutableArray<T>.Enumerator GetEnumerator() => _items.GetEnumerator();
		IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
		IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();
		#endregion

		#region 重写方法
		public override string ToString() => $"{typeof(T).Name}[{this.Count}]";
		#endregion
	}
}
