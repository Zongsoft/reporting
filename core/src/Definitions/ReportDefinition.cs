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
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Definitions;

/// <summary>表示一份已完成结构检查的只读报表定义。</summary>
public sealed partial class ReportDefinition
{
	#region 私有变量
	private readonly Dictionary<string, ComponentLocation> _components;
	#endregion

	#region 构造函数
	private ReportDefinition(Builder builder, Dictionary<string, ComponentLocation> components)
	{
		this.Version = builder.Version;
		this.Name = builder.Name;
		this.Title = builder.Title;
		this.Culture = builder.Culture;
		this.Sources = new(builder.Sources, source => source.Name);
		this.Parameters = new(builder.Parameters, parameter => parameter.Name);
		this.Datasets = new(builder.Datasets, dataset => dataset.Name);
		this.Calculations = new(builder.Calculations, calculation => calculation.Name);
		this.Resources = new(builder.Resources, resource => resource.Name);
		this.ReportHeader = builder.ReportHeader;
		this.Sections = new(builder.Sections, section => section.Name);
		this.ReportFooter = builder.ReportFooter;
		this.Extensions = [.. builder.Extensions];
		_components = components;
	}
	#endregion

	#region 静态属性
	/// <summary>获取当前报表定义的格式版本标记。</summary>
	public static Version CurrentVersion { get; } = new(0, 2);
	#endregion

	#region 公共属性
	/// <summary>获取报表定义格式版本。</summary>
	public Version Version { get; }
	/// <summary>获取逻辑名称。</summary>
	public string Name { get; }
	/// <summary>获取显示标题。</summary>
	public string Title { get; }
	/// <summary>获取用于显示的区域标记。</summary>
	public string Culture { get; }
	/// <summary>获取数据源声明。</summary>
	public NamedCollection<DataSourceDefinition> Sources { get; }
	/// <summary>获取报表参数。</summary>
	public NamedCollection<Parameter> Parameters { get; }
	/// <summary>获取数据集声明。</summary>
	public NamedCollection<DatasetDefinition> Datasets { get; }
	/// <summary>获取有序的计算声明。</summary>
	public NamedCollection<Calculation> Calculations { get; }
	/// <summary>获取资源声明。</summary>
	public NamedCollection<Resource> Resources { get; }
	/// <summary>获取整份报表的报表头。</summary>
	public Band? ReportHeader { get; }
	/// <summary>获取按排版顺序排列的节。</summary>
	public NamedCollection<Section> Sections { get; }
	/// <summary>获取整份报表的报表尾。</summary>
	public Band? ReportFooter { get; }
	/// <summary>获取按声明顺序排列的扩展。</summary>
	public ImmutableArray<Extension> Extensions { get; }
	#endregion

	#region 构造方法
	/// <summary>创建空白的报表定义构造器。</summary>
	/// <param name="name">报表逻辑名称。</param>
	/// <param name="title">显示标题。</param>
	/// <param name="culture">显示区域标记。</param>
	/// <param name="version">报表定义格式版本。</param>
	/// <returns>可逐步编辑的独立构造器。</returns>
	public static Builder CreateBuilder(string name, string title, string culture, Version version) => new(name, title, culture, version);

	/// <summary>从当前定义派生一个可编辑的副本，复用未变更的只读节点。</summary>
	/// <returns>拥有独立列表的构造器。</returns>
	public Builder ToBuilder() => new(this);
	#endregion

	#region 查找方法
	/// <summary>按名称在所有节和区段查找组件。</summary>
	/// <param name="name">全篇唯一的组件名称。</param>
	/// <param name="component">找到的组件。</param>
	/// <returns>找到指定组件时为真。</returns>
	public bool TryGetComponent(string name, [NotNullWhen(true)] out ComponentDefinition? component)
	{
		component = _components.TryGetValue(name, out var location) ? location.Component : null;
		return component != null;
	}

	/// <summary>按名称查找数据集或计算的输出结构。</summary>
	/// <param name="name">结果名称。</param>
	/// <param name="schema">找到的结果结构。</param>
	/// <returns>存在该结果声明时为真。</returns>
	public bool TryGetResultSchema(string name, [NotNullWhen(true)] out ResultSchema? schema)
	{
		schema = this.Datasets.TryGetValue(name, out var dataset) ? dataset.Schema :
			this.Calculations.TryGetValue(name, out var calculation) ? calculation.Schema : null;
		return schema != null;
	}
	#endregion

	#region 重写方法
	public override string ToString() => $"{this.Name} ({this.Version})";
	#endregion

	#region 嵌套类型
	// 区段名由 nameof 提供，仅在报告重名时拼接完整路径。
	private readonly struct ComponentLocation(ComponentDefinition component, string band, int sectionIndex, int itemIndex)
	{
		public ComponentDefinition Component { get; } = component;
		public string Path => sectionIndex < 0 ?
			$"{band}.Items[{itemIndex}].Name" :
			$"Sections[{sectionIndex}].{band}.Items[{itemIndex}].Name";
	}
	#endregion
}
