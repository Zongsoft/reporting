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

using System.Text;
using System.Globalization;

using Member = Zongsoft.Reporting.Definitions.DefinitionContract.Member;

namespace Zongsoft.Reporting.Definitions;

public static partial class ReportDefinitionReader
{
	#region 源位置
	internal readonly struct Anchor(int line, int column, int offset = -1, bool approximate = false)
	{
		public Location At(string path, bool nearby = false) => new(path, line, column, offset < 0 ? null : offset, approximate || nearby);
	}
	#endregion

	/// <summary>按先序保存源位置。只保留契约、坐标和整数索引，路径在查询时生成。</summary>
	internal sealed class SourceMap(bool xml)
	{
		#region 成员字段
		private readonly Index<Entry> _entries = new();
		private readonly Index<int> _items = new();
		#endregion

		#region 建立索引
		public int Add(int parent, Anchor anchor, Member? member = null, int index = -1)
		{
			int id = _entries.Count;
			_entries.Add(new Entry(parent, member, index, anchor) { End = id + 1 });
			return id;
		}

		public void Close(int id)
		{
			ref var entry = ref _entries[id];
			entry.End = _entries.Count;

			// 子集合先结束，父集合在此一次性追加连续的直属项编号。
			if(entry.Member?.Form == DefinitionContract.Form.Collection)
			{
				entry.Index = _items.Count;

				for(int i = id + 1; i < entry.End; i = _entries[i].End)
					_items.Add(i);

				entry.Count = _items.Count - entry.Index;
			}
		}

		public void MarkAmbiguous(int id) => _entries[id].Ambiguous = true;
		public void UseWildcard(int id) => _entries[id].Wildcard = true;
		public void UseParent(int id) => _entries[id].ParentAnchor = true;
		#endregion

		#region 位置查询
		public string Path(int id)
		{
			var path = new StringBuilder();
			this.Append(path, id, false);
			return path.ToString();
		}

		public Location Locate(int id, Anchor? anchor = null, bool nearby = false, string? suffix = null)
		{
			var path = new StringBuilder();
			this.Append(path, id, true);
			return (anchor ?? _entries[id].Point).At(path.Append(suffix).ToString(), nearby);
		}

		public bool TryGet(string path, out Location location)
		{
			int id = _entries.Count == 0 ? -1 : path.Length == 0 ? 0 : this.Find(0, path);
			location = id < 0 ? default : this.Locate(id);
			return id >= 0;
		}
		#endregion

		#region 私有方法
		private int Find(int parent, ReadOnlySpan<char> path)
		{
			int end = _entries[parent].End;

			for(int i = parent + 1; i < end; i = _entries[i].End)
			{
				ref readonly var entry = ref _entries[i];

				if(entry.Ambiguous || entry.Member == null)
					continue;

				var name = entry.Member.Path;

				if(name.Length == 0)
					return this.Find(i, path);

				if(path.SequenceEqual(nameof(DatasetDefinition.Schema)) && name.StartsWith("Schema.", StringComparison.Ordinal))
					return i;

				if(!path.StartsWith(name, StringComparison.Ordinal))
					continue;

				var tail = path[name.Length..];
				int id = i;

				if(tail.StartsWith('['))
				{
					int close = tail.IndexOf(']');

					if(close < 2 || (close > 2 && tail[1] == '0') || tail[1..close].IndexOfAnyExceptInRange('0', '9') >= 0 ||
						!int.TryParse(tail[1..close], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= entry.Count)
						return -1;

					id = _items[entry.Index + index];
					tail = tail[(close + 1)..];
				}

				if(tail.IsEmpty)
				{
					// 组件项与默认值没有额外模型层次，优先指向实际分支。
					if((entry.Member.Target == DefinitionContract.DefaultValue || (id != i && entry.Member.Target == DefinitionContract.Component)) &&
						_entries[id].End > id + 1)
						return _entries[id + 1].Ambiguous ? -1 : id + 1;

					return id;
				}

				if(tail.Length > 1 && tail[0] == '.')
					return this.Find(id, tail[1..]);
			}

			return -1;
		}

		private void Append(StringBuilder path, int id, bool source)
		{
			ref readonly var entry = ref _entries[id];

			if(entry.Parent < 0)
			{
				if(source && xml)
					path.Append("/report");

				return;
			}

			this.Append(path, entry.Parent, source);

			if(entry.Member is not Member member)
			{
				if(source && !xml)
					path.Append('/').Append(entry.Index);
				else
				{
					if(source)
					{
						ref readonly var collection = ref _entries[entry.Parent];
						path.Append('/').Append(collection.Wildcard ? "*" : collection.Member!.ItemName ?? "*");
					}

					path.Append('[').Append(entry.Index + (source ? 1 : 0)).Append(']');
				}

				return;
			}

			if(!source)
			{
				if(member.Path.Length > 0)
				{
					if(path.Length > 0)
						path.Append('.');

					path.Append(member.Path);
				}

				return;
			}

			if(xml && (entry.ParentAnchor || (member.Path.Length == 0 && _entries[entry.Parent].Member == null)))
				return;

			path.Append('/');

			if(xml && member.Form == DefinitionContract.Form.Attribute)
				path.Append('@');

			path.Append(xml && member.Form == DefinitionContract.Form.Text ? "text()" : member.Name);
		}
		#endregion

		#region 嵌套类型
		// 每份结果独占数据页，扩容只复制页引用。读取结束后不再写入，可并发查询。
		private sealed class Index<T>
		{
			private const int PAGE_SIZE = 64;
			private readonly List<T[]> _pages = [];

			public int Count { get; private set; }
			public ref T this[int index] => ref _pages[index / PAGE_SIZE][index % PAGE_SIZE];

			public void Add(T item)
			{
				int offset = this.Count % PAGE_SIZE;

				if(offset == 0)
					_pages.Add(new T[PAGE_SIZE]);

				_pages[^1][offset] = item;
				this.Count++;
			}
		}

		private struct Entry(int parent, Member? member, int index, Anchor point)
		{
			public readonly int Parent = parent;
			public readonly Member? Member = member;
			public readonly Anchor Point = point;
			public int Index = index;
			public int Count;
			public int End;
			public bool Ambiguous;
			public bool Wildcard;
			public bool ParentAnchor;
		}
		#endregion
	}
}
