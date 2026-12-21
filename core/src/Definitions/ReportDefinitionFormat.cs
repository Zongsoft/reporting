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

using System.Diagnostics.CodeAnalysis;

namespace Zongsoft.Reporting.Definitions;

/// <summary>表示报表定义文件的格式。</summary>
public sealed class ReportDefinitionFormat
{
	#region 静态字段
	/// <summary>以 JSON 表示的报表定义。</summary>
	public static readonly ReportDefinitionFormat Json = new(nameof(Json), "application/json", ".rptj");
	/// <summary>以 XML 表示的报表定义。</summary>
	public static readonly ReportDefinitionFormat Xml = new(nameof(Xml), "application/xml", ".rptx");
	#endregion

	#region 构造函数
	private ReportDefinitionFormat(string name, string type, string extension)
	{
		this.Name = name;
		this.Type = type;
		this.Extension = extension;
	}
	#endregion

	#region 公共属性
	/// <summary>获取格式名称。</summary>
	public string Name { get; }
	/// <summary>获取媒体类型。</summary>
	public string Type { get; }
	/// <summary>获取带前导点的文件扩展名。</summary>
	public string Extension { get; }
	#endregion

	#region 公共方法
	/// <summary>按格式名称或扩展名查找报表定义格式。</summary>
	public static bool TryGet(string? name, [NotNullWhen(true)] out ReportDefinitionFormat? format)
	{
		var key = name.AsSpan();

		if(key.StartsWith('.'))
			key = key[1..];

		format = Matches(key, Json) ? Json : Matches(key, Xml) ? Xml : null;
		return format != null;

		static bool Matches(ReadOnlySpan<char> value, ReportDefinitionFormat candidate) =>
			value.Equals(candidate.Name, StringComparison.OrdinalIgnoreCase) ||
			value.Equals(candidate.Extension.AsSpan(1), StringComparison.OrdinalIgnoreCase);
	}
	#endregion

	#region 重写方法
	public override string ToString() => this.Name;
	#endregion
}
