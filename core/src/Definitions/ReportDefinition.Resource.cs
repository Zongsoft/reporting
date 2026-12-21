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

partial class ReportDefinition
{
	/// <summary>引用具有固定修订的图片资源。</summary>
	/// <param name="name">资源在报表中的名称。</param>
	/// <param name="mediaType">PNG 或 JPEG 的媒体类型。</param>
	/// <param name="asset">资源修订引用。</param>
	public sealed class Resource(string name, string mediaType, RevisionReference asset)
	{
		#region 公共属性
		/// <summary>获取资源名称。</summary>
		public string Name { get; } = DefinitionUtility.Name(name);
		/// <summary>获取资源媒体类型。</summary>
		public string MediaType { get; } = IsMediaType(mediaType) ? mediaType :
			throw new ArgumentException(Properties.Resources.Definition_InvalidMedia_Message, nameof(mediaType));
		/// <summary>获取资源的固定修订引用。</summary>
		public RevisionReference Asset { get; } = asset ?? throw new ArgumentNullException(nameof(asset));
		#endregion

		#region 内部方法
		internal static bool IsMediaType(string? mediaType) =>
			string.Equals(mediaType, "image/png", StringComparison.OrdinalIgnoreCase) ||
			string.Equals(mediaType, "image/jpeg", StringComparison.OrdinalIgnoreCase);
		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Name} ({this.MediaType})";
		#endregion
	}

	/// <summary>保留指定命名空间中的文本扩展。</summary>
	/// <param name="namespace">扩展命名空间。</param>
	/// <param name="name">扩展名称。</param>
	/// <param name="revision">扩展修订号。</param>
	/// <param name="required">运行时是否必须支持该扩展。</param>
	/// <param name="value">原始文本值。</param>
	public sealed class Extension(string @namespace, string name, int revision, bool required, string value)
	{
		#region 公共属性
		/// <summary>获取扩展命名空间。</summary>
		public string Namespace { get; } = DefinitionUtility.Reference(@namespace);
		/// <summary>获取扩展名称。</summary>
		public string Name { get; } = DefinitionUtility.Name(name);
		/// <summary>获取扩展修订号。</summary>
		public int Revision { get; } = DefinitionUtility.Positive(revision);
		/// <summary>获取运行时是否必须支持该扩展。</summary>
		public bool Required { get; } = required;
		/// <summary>获取原始文本值。</summary>
		public string Value { get; } = value ?? throw new ArgumentNullException(nameof(value));
		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Namespace}/{this.Name}@{this.Revision}";
		#endregion
	}
}
