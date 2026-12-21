/*
 *   _____                                ______
 *  /_   /  ____  ____  ____  _________  / __/ /_
 *    / /  / __ \/ __ \/ __ \/ ___/ __ \/ /_/ __/
 *   / /__/ /_/ / / / / /_/ /\_ \/ /_/ / __/ /_
 *  /____/\____/_/ /_/\__  /____/\____/_/  \__/
 *                   /____/
 *
 * Authors:
 *   钟峰(Popeye Zhong) <zongsoft@qq.com>
 *
 * Copyright (c) Zongsoft Studio. All rights reserved.
 *
 * Licensed under the MIT License (see LICENSE).
 */

namespace Zongsoft.Reporting;

public abstract class ReportDescriptorBase : IReportDescriptor
{
	#region 构造函数
	protected ReportDescriptorBase(string key, string name, string type, string? url = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		this.Key = key;
		this.Name = name;
		this.Type = type;
		this.Url = url;
	}
	#endregion

	#region 公共属性
	public string Key { get; }
	public string Name { get; }
	public string Type { get; }
	public string? Url { get; }
	#endregion

	#region 抽象方法
	public abstract ValueTask<Stream> OpenAsync(CancellationToken cancellation = default);
	#endregion
}

/// <summary>从 Zongsoft 文件系统读取报表。文件路径仅用作默认定位键，发布时应显式指定目录键。</summary>
public class FileReportDescriptor : ReportDescriptorBase
{
	#region 构造函数
	public FileReportDescriptor(string filePath) : this(null, null, null, filePath) { }
	public FileReportDescriptor(string? key, string? name, string? type, string filePath) :
		this(key, name, type, Parse(filePath)) { }

	public FileReportDescriptor(Zongsoft.IO.FileInfo file) : this(null, null, null, file) { }
	public FileReportDescriptor(string? key, string? name, string? type, Zongsoft.IO.FileInfo file) :
		this(key, name, type, (file ?? throw new ArgumentNullException(nameof(file))).Path) { }

	private FileReportDescriptor(string? key, string? name, string? type, Zongsoft.IO.Path path) :
		base(string.IsNullOrEmpty(key) ? path.Url : key,
			string.IsNullOrEmpty(name) ? path.FileName : name,
			string.IsNullOrEmpty(type) ? Path.GetExtension(path.FileName).TrimStart('.') : type,
			Zongsoft.IO.FileSystem.GetUrl(path.Url))
	{
		this.FilePath = path.Url;
	}
	#endregion

	public string FilePath { get; }

	public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		return Zongsoft.IO.FileSystem.File.OpenAsync(this.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, cancellation);
	}

	private static Zongsoft.IO.Path Parse(string filePath)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
		return Zongsoft.IO.Path.Parse(filePath);
	}
}
