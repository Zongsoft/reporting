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

using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Runtime;

/// <summary>表示受信范围内固定的一组查询批准项，按报表声明选择编译所需的查询描述。</summary>
public sealed partial class QueryCatalog
{
	#region 私有变量
	private readonly Dictionary<string, Entry> _entries;
	private readonly ReportCompiler.Dependencies _dependencies;
	#endregion

	#region 构造函数
	/// <summary>从已核实的批准项建立只读查询目录。</summary>
	/// <param name="entries">同一受信范围内的批准项，批准标识和查询选择键均须唯一。</param>
	public QueryCatalog(IEnumerable<Entry> entries)
	{
		ArgumentNullException.ThrowIfNull(entries);
		if(entries is ImmutableArray<Entry> { IsDefault: true })
			throw new ArgumentException(Properties.Resources.Definition_Required_Message, nameof(entries));

		var items = entries.ToImmutableArray();
		if(items.Contains(null!))
			throw new ArgumentException(Properties.Resources.Definition_Required_Message, nameof(entries));

		_dependencies = new(items.Select(item => item.Dependency));
		_entries = items.ToDictionary(item => item.ApprovalId, StringComparer.Ordinal);
	}
	#endregion

	#region 查询方法
	/// <summary>按报表声明的首次使用顺序解析查询批准项，不读取业务数据。</summary>
	/// <param name="definition">已冻结的报表定义。</param>
	/// <param name="cancellation">取消解析的令牌。</param>
	/// <returns>去重后的查询描述，不含宿主供数和未使用的批准项。</returns>
	/// <exception cref="ReportDefinitionException">找不到匹配的来源或查询批准项。</exception>
	public ImmutableArray<ReportCompiler.Dependencies.Query> Resolve(ReportDefinition definition, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(definition);
		cancellation.ThrowIfCancellationRequested();

		var diagnostics = ImmutableArray.CreateBuilder<ReportDiagnostic>();
		var result = ImmutableArray.CreateBuilder<ReportCompiler.Dependencies.Query>();
		var selected = new HashSet<string>(StringComparer.Ordinal);

		for(int i = 0; i < definition.Datasets.Count; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			if(definition.Datasets[i].Binding is DatasetBinding.Supplied)
				continue;

			// 编译器在离线校验时检查来源。单独解析目录时也要报告缺失的来源别名。
			int count = diagnostics.Count;
			var query = _dependencies.Resolve(definition, i, diagnostics);

			if(query == null)
			{
				if(diagnostics.Count == count)
					diagnostics.Add(ReportDiagnostic.Factory.Source($"Datasets[{i}].Binding.SourceName"));
			}
			else if(selected.Add(query.Requirement.Id))
				result.Add(query);
		}

		cancellation.ThrowIfCancellationRequested();
		if(diagnostics.Count > 0)
			throw new ReportDefinitionException(diagnostics.DrainToImmutable());

		return result.DrainToImmutable();
	}

	internal bool TryGetEntry(string approvalId, [NotNullWhen(true)] out Entry? entry) => _entries.TryGetValue(approvalId, out entry);
	#endregion

	#region 嵌套类型
	/// <summary>描述查询所用的固定来源与驱动契约，不包含凭据。</summary>
	public sealed class Source
	{
		/// <summary>创建固定来源的描述。</summary>
		/// <param name="key">来源的逻辑引用及固定修订。</param>
		/// <param name="sourceId">受信范围内的稳定来源标识。</param>
		/// <param name="driver">驱动名。</param>
		/// <param name="driverVersion">固定的驱动契约版本。</param>
		public Source(RevisionReference key, string sourceId, string driver, string driverVersion)
		{
			this.Key = key ?? throw new ArgumentNullException(nameof(key));
			this.SourceId = DefinitionUtility.Label(sourceId);
			this.Driver = DefinitionUtility.Name(driver);
			this.DriverVersion = DefinitionUtility.Label(driverVersion);
		}

		/// <summary>获取来源的逻辑引用及固定修订。</summary>
		public RevisionReference Key { get; }
		/// <summary>获取来源标识。</summary>
		public string SourceId { get; }
		/// <summary>获取驱动名。</summary>
		public string Driver { get; }
		/// <summary>获取固定的驱动契约版本。</summary>
		public string DriverVersion { get; }

		public override string ToString() => $"{this.Key} ({this.Driver})";
	}

	/// <summary>表示已核实的一项查询批准及其编译视图。</summary>
	public sealed partial class Entry
	{
		#region 构造函数
		private Entry(Source source, string approvalId, QueryRequest request, QueryDescriptor descriptor, Checksum digest, RevisionReference? shared)
		{
			this.Source = source ?? throw new ArgumentNullException(nameof(source));
			this.Request = request ?? throw new ArgumentNullException(nameof(request));
			ArgumentNullException.ThrowIfNull(descriptor);

			using var hash = new ReportCompiler.DigestWriter("Query");
			hash.Text(source.Key.Reference);
			hash.Number(source.Key.Revision);
			hash.Text(source.SourceId);
			hash.Text(source.Driver);
			hash.Text(source.DriverVersion);
			hash.Request(request);
			hash.Descriptor(descriptor);
			hash.Digest(digest);
			hash.Byte(shared == null ? (byte)0 : (byte)1);

			if(shared == null)
				this.Dependency = new(approvalId, descriptor, hash.Content(), source.Key.Reference, source.Driver, request);
			else
			{
				hash.Text(shared.Reference);
				hash.Number(shared.Revision);
				this.Dependency = new(approvalId, descriptor, hash.Content(), shared);
			}
		}
		#endregion

		#region 公共属性
		/// <summary>获取固定来源。</summary>
		public Source Source { get; }
		/// <summary>获取受信范围内的批准标识。</summary>
		public string ApprovalId => this.Dependency.Requirement.Id;
		/// <summary>获取实际执行请求。</summary>
		public QueryRequest Request { get; }
		/// <summary>获取公开的查询契约。</summary>
		public QueryDescriptor Descriptor => this.Dependency.Descriptor;
		/// <summary>获取共享数据集修订，直接查询时为空。</summary>
		public RevisionReference? Shared => this.Dependency.Shared;
		internal ReportCompiler.Dependencies.Query Dependency { get; }
		#endregion

		#region 公共方法
		/// <summary>从已核实的直接查询创建批准项。</summary>
		/// <param name="source">固定来源。</param>
		/// <param name="approvalId">受信范围内的唯一批准标识。</param>
		/// <param name="request">获准的完整请求。</param>
		/// <param name="descriptor">公开查询契约。</param>
		/// <param name="digest">宿主核实的私有映射及批准资料的 SHA256 摘要。</param>
		/// <returns>可装入查询目录的固定批准项。</returns>
		public static Entry ForQuery(Source source, string approvalId, QueryRequest request, QueryDescriptor descriptor, Checksum digest) =>
			new(source, approvalId, request, descriptor, digest, null);

		public override string ToString() => this.ApprovalId;
		#endregion
	}
	#endregion
}
