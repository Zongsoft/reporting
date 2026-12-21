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
using System.Collections.Immutable;

using Zongsoft.Common;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Catalogs;

partial class ReportManifest
{
	#region 常量定义
	private const int MAXIMUM_USES = 4096;
	private const int MAXIMUM_DEPTH = DefinitionContract.MAXIMUM_DEPTH;
	private const int MAXIMUM_PATH_BYTES = 16 * 1024;
	private const int MAXIMUM_TOTAL_BYTES = DefinitionContract.MAXIMUM_BYTES;
	private static readonly UTF8Encoding _encoding = new(false, true);
	#endregion

	#region 规范编码
	private Checksum Compute()
	{
		using var writer = new ReportCompiler.DigestWriter("Dependencies");
		var known = new Dictionary<Key, ReportCompiler.Requirement>(this.Dependencies.Length);
		var counts = new int[4];
		writer.Number(this.Dependencies.Length);

		foreach(var item in this.Dependencies)
		{
			var key = item.Identity;
			var requirement = new ReportCompiler.Requirement((ReportCompiler.Kind)key.Kind, key.Id, key.Revision, item.Digest);

			if(!known.TryAdd(key, requirement))
				throw Invalid();
			if(++counts[(int)key.Kind] > DefinitionContract.MAXIMUM_ITEMS)
				throw Limit();

			writer.Key(requirement);
			writer.Digest(item.Digest);
		}

		var used = new HashSet<Key>();
		var paths = new HashSet<Use>(new PathComparer());
		int remaining = MAXIMUM_TOTAL_BYTES;
		writer.Number(this.Uses.Length);

		foreach(var use in this.Uses)
		{
			if(use == null || !known.TryGetValue(use.Target, out var target))
				throw Invalid();
			if(use.Size > remaining)
				throw Limit();
			if(!paths.Add(use))
				throw Invalid();

			remaining -= use.Size;
			used.Add(use.Target);
			writer.Number(use.Path.Length);

			foreach(var segment in use.Path)
				writer.Text(segment);

			writer.Key(target);
		}

		if(used.Count != known.Count)
			throw Invalid();

		return writer.Finish();
	}

	private static int Compare(Dependency left, Dependency right)
	{
		var first = left.Identity;
		var second = right.Identity;
		int order = first.Kind.CompareTo(second.Kind);

		if(order == 0)
			order = string.CompareOrdinal(first.Id, second.Id);

		return order != 0 ? order : Nullable.Compare(first.Revision, second.Revision);
	}
	#endregion

	#region 输入校验
	private static void CheckCount(int dependencies, int uses)
	{
		if(dependencies > DefinitionContract.MAXIMUM_ITEMS * 3 || uses > MAXIMUM_USES)
			throw Limit();
	}

	private static bool Valid(Checksum digest) => digest.Name == "SHA256" && digest.Value.Length == 32;
	private static Checksum Copy(Checksum digest) => new("SHA256", digest.Value.ToArray());

	private static bool Valid(string? value, int length) => SizeOf(value, length) > 0;

	private static int SizeOf(string? value, int length)
	{
		if(string.IsNullOrEmpty(value) || value.Length > length || char.IsWhiteSpace(value[0]) ||
			char.IsWhiteSpace(value[^1]) || value.Any(char.IsControl))
			return -1;

		try
		{
			return _encoding.GetByteCount(value);
		}
		catch(EncoderFallbackException)
		{
			return -1;
		}
	}

	private static int Measure(ImmutableArray<string> path)
	{
		int size = sizeof(int);
		foreach(var part in path)
		{
			int length = SizeOf(part, MAXIMUM_PATH_BYTES);
			if(length <= 0)
				throw new ArgumentException(Properties.Resources.Manifest_Invalid_Message, nameof(path));

			size += sizeof(int) + length;
			if(size > MAXIMUM_PATH_BYTES)
				throw new ArgumentException(Properties.Resources.Manifest_Limit_Message, nameof(path));
		}

		return size;
	}

	private static InvalidDataException Invalid() => new(Properties.Resources.Manifest_Invalid_Message);
	private static InvalidDataException Limit() => new(Properties.Resources.Manifest_Limit_Message);
	#endregion

	#region 嵌套类型
	// 位置按种类及原始分段比较。不同标识引用同种类的同一位置也视为重复。
	private sealed class PathComparer : IEqualityComparer<Use>
	{
		public bool Equals(Use? x, Use? y) => ReferenceEquals(x, y) || x != null && y != null &&
			x.Target.Kind == y.Target.Kind && x.Path.AsSpan().SequenceEqual(y.Path.AsSpan());

		public int GetHashCode(Use item)
		{
			var hash = new HashCode();
			hash.Add(item.Target.Kind);

			foreach(var part in item.Path)
				hash.Add(part, StringComparer.Ordinal);

			return hash.ToHashCode();
		}
	}
	#endregion
}
