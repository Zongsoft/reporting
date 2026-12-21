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

/// <summary>检查报表声明与受信依赖，生成可复用的执行计划。</summary>
public static partial class ReportCompiler
{
	/// <summary>宿主提供的一组固定依赖。集合只包含元数据，不持有可执行对象。</summary>
	public sealed partial class Dependencies
	{
		#region 私有变量
		private readonly Dictionary<RevisionReference, Function> _functions = [];
		private readonly Dictionary<string, Resource> _resources = new(StringComparer.Ordinal);
		private readonly Dictionary<RevisionReference, Query> _shared = [];
		private readonly Dictionary<(string, string, QueryRequest), Query> _queries = [];
		#endregion

		#region 构造函数
		/// <summary>复制受信描述。重复批准、选择键或本地资源名均不允许。</summary>
		public Dependencies(IEnumerable<Query>? queries = null, IEnumerable<Function>? functions = null, IEnumerable<Resource>? resources = null)
		{
			this.Queries = queries?.ToImmutableArray() ?? [];
			this.Functions = functions?.ToImmutableArray() ?? [];
			this.Resources = resources?.ToImmutableArray() ?? [];

			var approvals = new HashSet<string>(StringComparer.Ordinal);
			for(int i = 0; i < this.Queries.Length; i++)
			{
				var query = this.Queries[i];
				ArgumentNullException.ThrowIfNull(query);
				if(!approvals.Add(query.Requirement.Id))
					throw Duplicate($"Queries[{i}].ApprovalId");

				if(query.Shared != null)
				{
					if(!_shared.TryAdd(query.Shared, query))
						throw Duplicate($"Queries[{i}].Shared");
				}
				else if(!_queries.TryAdd((query.SourceReference!, query.Driver!, query.Request!), query))
					throw Duplicate($"Queries[{i}].Request");
			}

			for(int i = 0; i < this.Functions.Length; i++)
			{
				var function = this.Functions[i];
				ArgumentNullException.ThrowIfNull(function);
				if(!_functions.TryAdd(function.ToReference(), function))
					throw Duplicate($"Functions[{i}].Reference");
			}

			for(int i = 0; i < this.Resources.Length; i++)
			{
				var resource = this.Resources[i];
				ArgumentNullException.ThrowIfNull(resource);
				if(!_resources.TryAdd(resource.Name, resource))
					throw Duplicate($"Resources[{i}].Name");
			}
		}
		#endregion

		#region 公共属性
		/// <summary>获取空清单。</summary>
		public static Dependencies Empty { get; } = new();
		/// <summary>获取可用的查询批准项。</summary>
		public ImmutableArray<Query> Queries { get; }
		/// <summary>获取可用的函数签名。</summary>
		public ImmutableArray<Function> Functions { get; }
		/// <summary>获取资源的固定内容依据。</summary>
		public ImmutableArray<Resource> Resources { get; }
		#endregion

		#region 解析方法
		/// <summary>按精确引用和修订查找函数。</summary>
		public bool TryGetFunction(RevisionReference reference, [NotNullWhen(true)] out Function? function) =>
			_functions.TryGetValue(reference, out function);

		internal Query? Resolve(ReportDefinition definition, int index, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
		{
			var path = $"Datasets[{index}].Binding";
			switch(definition.Datasets[index].Binding)
			{
				case DatasetBinding.Shared shared:
					if(_shared.TryGetValue(new(shared.Reference, shared.Revision), out var entry))
						return entry;

					diagnostics.Add(_shared.Keys.Any(key => key.Reference == shared.Reference) ?
						ReportDiagnostic.Factory.Revision(path + ".Revision") : ReportDiagnostic.Factory.Missing(path + ".Reference"));
					break;
				case DatasetBinding.Query query when definition.Sources.TryGetValue(query.SourceName, out var source):
					if(_queries.TryGetValue((source.Reference, source.Driver, query.Request), out var direct))
						return direct;

					diagnostics.Add(ReportDiagnostic.Factory.Missing(path + ".Request"));
					break;
			}

			return null;
		}

		internal Function? Resolve(ReportDefinition.Calculation calculation, int index, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
		{
			if(this.TryGetFunction(calculation.Function, out var function))
				return function;

			var path = $"Calculations[{index}].Function";
			diagnostics.Add(_functions.Keys.Any(key => key.Reference == calculation.Function.Reference) ?
				ReportDiagnostic.Factory.Revision(path + ".Revision") : ReportDiagnostic.Factory.Missing(path + ".Reference"));
			return null;
		}

		internal Resource? Resolve(ReportDefinition.Resource declaration, int index, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
		{
			var path = $"Resources[{index}]";
			if(!_resources.TryGetValue(declaration.Name, out var resource))
				diagnostics.Add(ReportDiagnostic.Factory.Missing(path + ".Name"));
			else if(resource.Asset.Reference != declaration.Asset.Reference)
				diagnostics.Add(ReportDiagnostic.Factory.Contract(path + ".Asset.Reference"));
			else if(resource.Asset.Revision != declaration.Asset.Revision)
				diagnostics.Add(ReportDiagnostic.Factory.Revision(path + ".Asset.Revision"));
			else if(!string.Equals(resource.MediaType, declaration.MediaType, StringComparison.OrdinalIgnoreCase))
				diagnostics.Add(ReportDiagnostic.Factory.Contract(path + ".MediaType"));
			else
				return resource;

			return null;
		}

		private static ArgumentException Duplicate(string path) => new(string.Format(Properties.Resources.Compilation_Duplicate_Message, path), path);
		#endregion

		#region 查询与资源
		/// <summary>一项查询批准的编译视图。共享入口不公开底层请求。</summary>
		public sealed class Query
		{
			internal Query(string approvalId, QueryDescriptor descriptor, Checksum content, RevisionReference shared) :
				this(approvalId, descriptor, content)
			{
				this.Shared = shared;
			}

			internal Query(string approvalId, QueryDescriptor descriptor, Checksum content, string sourceReference, string driver, QueryRequest request) :
				this(approvalId, descriptor, content)
			{
				this.SourceReference = sourceReference;
				this.Driver = driver;
				this.Request = request;
			}

			private Query(string approvalId, QueryDescriptor descriptor, Checksum content)
			{
				this.Requirement = new(Kind.Query, DefinitionUtility.Reference(approvalId), null, content);
				this.Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
			}

			/// <summary>获取公开查询契约。</summary>
			public QueryDescriptor Descriptor { get; }
			/// <summary>获取共享入口的固定修订。</summary>
			public RevisionReference? Shared { get; }
			/// <summary>获取直接查询的来源引用。</summary>
			public string? SourceReference { get; }
			/// <summary>获取直接查询的驱动名。</summary>
			public string? Driver { get; }
			/// <summary>获取直接查询的完整逻辑请求。</summary>
			public QueryRequest? Request { get; }
			internal Requirement Requirement { get; }
			public override string ToString() => this.Requirement.Id;
		}

		/// <summary>一个已核实的资源修订及其内容依据。</summary>
		public sealed class Resource
		{
			/// <summary>用宿主解析的资源和原始内容摘要生成固定依赖。</summary>
			public Resource(ReportDefinition.Resource resource, Checksum digest)
			{
				ArgumentNullException.ThrowIfNull(resource);
				this.Name = resource.Name;
				this.Asset = resource.Asset;
				this.MediaType = resource.MediaType;
				using var hash = new DigestWriter("Resource");
				hash.Text(this.MediaType.ToLowerInvariant());
				hash.Digest(digest);
				this.Requirement = new(Kind.Resource, this.Asset.Reference, this.Asset.Revision, hash.Content());
			}

			/// <summary>获取本地名称。</summary>
			public string Name { get; }
			/// <summary>获取资源修订。</summary>
			public RevisionReference Asset { get; }
			/// <summary>获取媒体类型。</summary>
			public string MediaType { get; }
			internal Requirement Requirement { get; }
			public override string ToString() => this.Name;
		}
		#endregion
	}
}
