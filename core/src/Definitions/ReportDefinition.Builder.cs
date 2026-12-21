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

using System.Globalization;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinition
{
	/// <summary>分步组装报表定义。每次构造均生成独立的只读快照，可继续编辑或修正。</summary>
	public sealed class Builder
	{
		#region 构造函数
		internal Builder(string name, string title, string culture, Version version)
		{
			this.Name = DefinitionUtility.Name(name);
			this.Title = title;
			this.Culture = culture;
			ArgumentNullException.ThrowIfNull(version);
			this.Version = version == CurrentVersion ? version : throw new ArgumentException(Properties.Resources.Definition_InvalidVersion_Message, nameof(version));
			this.Sources = [];
			this.Parameters = [];
			this.Datasets = [];
			this.Calculations = [];
			this.Resources = [];
			this.Sections = [];
			this.Extensions = [];
		}

		internal Builder(ReportDefinition definition)
		{
			this.Name = definition.Name;
			this.Title = definition.Title;
			this.Culture = definition.Culture;
			this.Version = definition.Version;
			this.ReportHeader = definition.ReportHeader;
			this.ReportFooter = definition.ReportFooter;
			this.Sources = [.. definition.Sources];
			this.Parameters = [.. definition.Parameters];
			this.Datasets = [.. definition.Datasets];
			this.Calculations = [.. definition.Calculations];
			this.Resources = [.. definition.Resources];
			this.Sections = [.. definition.Sections];
			this.Extensions = [.. definition.Extensions];
		}
		#endregion

		#region 公共属性
		/// <summary>获取报表定义格式版本。</summary>
		public Version Version { get; }
		/// <summary>获取逻辑名称。</summary>
		public string Name { get; }
		/// <summary>获取或设置显示标题。</summary>
		public string Title { get; set; }
		/// <summary>获取或设置用于显示的区域标记。</summary>
		public string Culture { get; set; }
		/// <summary>获取数据源声明。</summary>
		public IList<DataSourceDefinition> Sources { get; }
		/// <summary>获取报表参数。</summary>
		public IList<Parameter> Parameters { get; }
		/// <summary>获取数据集声明。</summary>
		public IList<DatasetDefinition> Datasets { get; }
		/// <summary>获取有序的计算声明。</summary>
		public IList<Calculation> Calculations { get; }
		/// <summary>获取资源声明。</summary>
		public IList<Resource> Resources { get; }
		/// <summary>获取或设置整份报表的报表头。</summary>
		public Band? ReportHeader { get; set; }
		/// <summary>获取按排版顺序排列的节。</summary>
		public IList<Section> Sections { get; }
		/// <summary>获取或设置整份报表的报表尾。</summary>
		public Band? ReportFooter { get; set; }
		/// <summary>获取按声明顺序排列的扩展。</summary>
		public IList<Extension> Extensions { get; }
		#endregion

		#region 公共方法
		/// <summary>按名称定位当前编辑列表中唯一的节。增删或换序后应重新定位。</summary>
		/// <param name="name">区分大小写的节名称。</param>
		/// <returns>该节在当前列表中从零开始的下标。</returns>
		/// <exception cref="KeyNotFoundException">列表中不存在该节。</exception>
		/// <exception cref="InvalidOperationException">列表中有多个同名的节。</exception>
		public int GetSectionIndex(string name)
		{
			ArgumentNullException.ThrowIfNull(name);
			int index = -1;

			for(int i = 0; i < this.Sections.Count; i++)
			{
				if(!string.Equals(this.Sections[i]?.Name, name, StringComparison.Ordinal))
					continue;

				if(index >= 0)
					throw new InvalidOperationException(Properties.Resources.Definition_SectionAmbiguous_Message);

				index = i;
			}

			return index >= 0 ? index : throw new KeyNotFoundException(Properties.Resources.Definition_SectionMissing_Message);
		}

		/// <summary>构造只读的报表定义。</summary>
		/// <returns>通过结构检查的定义。</returns>
		/// <exception cref="ReportDefinitionException">存在阻止构造的结构错误。</exception>
		public ReportDefinition Build() => this.TryBuild(out var definition, out var diagnostics) ? definition : throw new ReportDefinitionException(diagnostics);

		/// <summary>检查结构及名称唯一性。引用关系由 <see cref="ReportDefinitionValidator"/> 另行检查。</summary>
		/// <param name="definition">成功时为新的定义，失败时为空。</param>
		/// <param name="diagnostics">按声明顺序排列的构造诊断。</param>
		/// <returns>成功生成定义时为真。</returns>
		public bool TryBuild([NotNullWhen(true)] out ReportDefinition? definition, out ImmutableArray<ReportDiagnostic> diagnostics) =>
			this.TryBuildCore(null, default, out definition, out diagnostics, out _);
		#endregion

		#region 内部方法
		internal bool TryBuildCore(int? limit, CancellationToken cancellation, [NotNullWhen(true)] out ReportDefinition? definition,
			out ImmutableArray<ReportDiagnostic> diagnostics, out bool truncated)
		{
			if(limit < 0)
				throw new ArgumentOutOfRangeException(nameof(limit));

			cancellation.ThrowIfCancellationRequested();

			ImmutableArray<ReportDiagnostic>.Builder? errors = null;
			var components = new Dictionary<string, ComponentLocation>(StringComparer.Ordinal);

			truncated = !Check();
			diagnostics = errors?.ToImmutable() ?? [];
			cancellation.ThrowIfCancellationRequested();

			definition = truncated || ReportDiagnostic.HasErrors(diagnostics) ? null : new ReportDefinition(this, components);
			cancellation.ThrowIfCancellationRequested();
			return definition != null;

			// 额度允许恰好用完，只有发现下一项问题时才中止检查。
			ImmutableArray<ReportDiagnostic>.Builder? Reserve()
			{
				if(limit.HasValue && (errors?.Count ?? 0) >= limit.Value)
					return null;

				return errors ??= ImmutableArray.CreateBuilder<ReportDiagnostic>();
			}

			bool Check()
			{
				if(!DefinitionUtility.IsLabel(this.Title))
				{
					if(Reserve() is not { } issues)
						return false;

					issues.Add(ReportDiagnostic.Factory.Title());
				}

				if(!IsCulture(this.Culture))
				{
					if(Reserve() is not { } issues)
						return false;

					issues.Add(ReportDiagnostic.Factory.Culture());
				}

				if(!CheckNames(this.Sources, nameof(this.Sources), static item => item.Name, out _) ||
				   !CheckNames(this.Parameters, nameof(this.Parameters), static item => item.Name, out _) ||
				   !CheckNames(this.Datasets, nameof(this.Datasets), static item => item.Name, out var datasets) ||
				   !CheckNames(this.Calculations, nameof(this.Calculations), static item => item.Name, out _, datasets) ||
				   !CheckNames(this.Resources, nameof(this.Resources), static item => item.Name, out _) ||
				   !CheckBand(this.ReportHeader, nameof(this.ReportHeader)))
					return false;

				if(this.Sections.Count == 0)
				{
					if(Reserve() is not { } issues)
						return false;

					issues.Add(ReportDiagnostic.Factory.Required(nameof(this.Sections)));
				}

				var sections = new Dictionary<string, int>(this.Sections.Count, StringComparer.Ordinal);

				for(int i = 0; i < this.Sections.Count; i++)
				{
					cancellation.ThrowIfCancellationRequested();
					var section = this.Sections[i];

					if(section == null)
					{
						if(!Missing(nameof(this.Sections), i))
							return false;

						continue;
					}

					if(!sections.TryAdd(section.Name, i) && !Duplicate(nameof(this.Sections), i, nameof(this.Sections), sections[section.Name]))
						return false;

					if(!CheckBand(section.PageHeader, nameof(section.PageHeader), i) ||
					   !CheckBand(section.Body, nameof(section.Body), i) ||
					   !CheckBand(section.PageFooter, nameof(section.PageFooter), i))
						return false;
				}

				if(!CheckBand(this.ReportFooter, nameof(this.ReportFooter)))
					return false;

				if(this.Extensions.Count == 0)
					return true;

				var extensions = new Dictionary<(string, string), int>(this.Extensions.Count);

				for(int i = 0; i < this.Extensions.Count; i++)
				{
					cancellation.ThrowIfCancellationRequested();
					var extension = this.Extensions[i];

					if(extension == null)
					{
						if(!Missing(nameof(this.Extensions), i))
							return false;

						continue;
					}

					var key = (extension.Namespace, extension.Name);

					if(!extensions.TryAdd(key, i) && !Duplicate(nameof(this.Extensions), i, nameof(this.Extensions), extensions[key]))
						return false;
				}

				return true;
			}

			bool CheckNames<T>(IList<T> items, string group, Func<T, string> getName, out Dictionary<string, int>? names,
				Dictionary<string, int>? datasets = null) where T : class
			{
				names = null;

				if(items.Count == 0)
					return true;

				names = new(items.Count, StringComparer.Ordinal);

				for(int i = 0; i < items.Count; i++)
				{
					cancellation.ThrowIfCancellationRequested();
					var item = items[i];

					if(item == null)
					{
						if(!Missing(group, i))
							return false;

						continue;
					}

					var name = getName(item);

					// 计算与数据集共用结果名称，始终关联最早的声明。
					if(datasets != null && datasets.TryGetValue(name, out var first))
					{
						if(!Duplicate(group, i, nameof(this.Datasets), first))
							return false;
					}
					else if(!names.TryAdd(name, i) && !Duplicate(group, i, group, names[name]))
						return false;
				}

				return true;
			}

			bool CheckBand(Band? band, string role, int sectionIndex = -1)
			{
				if(band == null)
					return true;

				components.EnsureCapacity(band.Items.Count);

				for(int i = 0; i < band.Items.Count; i++)
				{
					cancellation.ThrowIfCancellationRequested();
					var item = band.Items[i];
					var location = new ComponentLocation(item, role, sectionIndex, i);

					if(!components.TryAdd(item.Name, location))
					{
						if(Reserve() is not { } issues)
							return false;

						issues.Add(ReportDiagnostic.Factory.Duplicate(location.Path, components[item.Name].Path));
					}
				}

				return true;
			}

			bool Missing(string group, int index)
			{
				if(Reserve() is not { } issues)
					return false;

				issues.Add(ReportDiagnostic.Factory.Required($"{group}[{index}]"));
				return true;
			}

			bool Duplicate(string group, int index, string firstGroup, int first)
			{
				if(Reserve() is not { } issues)
					return false;

				issues.Add(ReportDiagnostic.Factory.Duplicate($"{group}[{index}].Name", $"{firstGroup}[{first}].Name"));
				return true;
			}
		}
		#endregion

		#region 私有方法
		private static bool IsCulture(string culture)
		{
			if(!DefinitionUtility.IsLabel(culture) || culture.Contains('_') || culture.Contains("--", StringComparison.Ordinal) ||
				culture.StartsWith('-') || culture.EndsWith('-'))
				return false;

			try
			{
				return CultureInfo.GetCultureInfo(culture).Name.Length > 0;
			}
			catch(CultureNotFoundException)
			{
				return false;
			}
		}
		#endregion

		#region 重写方法
		public override string ToString() => $"{this.Name} ({this.Version})";
		#endregion
	}
}
