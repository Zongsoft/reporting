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
using System.Collections.Immutable;
using System.Security.Cryptography;

using Zongsoft.Common;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Data.Http;

/// <summary>执行受信宿主装配的 HTTP 命名查询。每次打开独占分页状态，借用宿主的受控客户端。</summary>
public sealed partial class HttpQueryDriver : IQueryDriver
{
	#region 私有变量
	private const string VERSION_HEADER = "X-Result-Version";
	private readonly Dictionary<string, Binding> _bindings = new(StringComparer.Ordinal);
	#endregion

	#region 构造函数
	/// <summary>装配当前业务作用域内的查询入口。</summary>
	/// <param name="bindings">绑定到固定来源的命令，批准标识不得重复。</param>
	public HttpQueryDriver(IEnumerable<Binding> bindings)
	{
		ArgumentNullException.ThrowIfNull(bindings);

		foreach(var binding in bindings)
		{
			ArgumentNullException.ThrowIfNull(binding);
			if(!_bindings.TryAdd(binding.Entry.ApprovalId, binding))
				throw new ArgumentException(Properties.Resources.Http_Binding_Message, nameof(bindings));
		}
	}
	#endregion

	#region 驱动方法
	/// <inheritdoc/>
	public string Name => "http";

	/// <inheritdoc/>
	public void Validate(QueryContext context)
	{
		var binding = this.GetBinding(context);
		_ = binding.BuildPath(context.GetInputs(binding.Entry));
	}

	/// <inheritdoc/>
	public ValueTask<DatasetReader> OpenAsync(QueryContext context, DatasetReader.Limits limits, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(limits);
		cancellation.ThrowIfCancellationRequested();
		var binding = this.GetBinding(context);
		var path = binding.BuildPath(context.GetInputs(binding.Entry));
		var pages = new Pages(binding, path, limits.MaxRows);
		var rows = pages.CreateReader(context.Schema, limits);
		return ValueTask.FromResult(rows);
	}

	private Binding GetBinding(QueryContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		return _bindings.TryGetValue(context.ApprovalId, out var binding) ? binding :
			throw new InvalidOperationException(Properties.Resources.Http_Binding_Message);
	}
	#endregion

	#region 查询装配
	/// <summary>将映射、固定来源和本次受控客户端装配到同一个批准入口。客户端由宿主负责释放、逐页认证和出站限制，须禁用自动重定向、Cookie、自动解压及重试。</summary>
	public sealed class Binding
	{
		#region 构造函数
		/// <summary>批准直接使用指定映射。</summary>
		/// <param name="mapping">受信命令映射。</param>
		/// <param name="source">获准的 HTTP 来源修订。</param>
		/// <param name="approvalId">批准标识。</param>
		/// <param name="client">设有 HTTPS 目录根地址的受控客户端。</param>
		/// <param name="siteId">映射要求校验站点时，由当前受信业务作用域提供的站点编号。</param>
		/// <param name="allowLive">是否明确允许实时读取，默认为否。</param>
		public Binding(Mapping mapping, QueryCatalog.Source source, string approvalId, HttpClient client, uint? siteId = null, bool allowLive = false) :
			this(mapping, source, client, siteId, allowLive)
		{
			this.Entry = QueryCatalog.Entry.ForQuery(source, approvalId, new QueryRequest.Command(mapping.QualifiedName), mapping.Descriptor, this.Digest());
		}

		/// <summary>仅批准通过共享修订使用指定映射。</summary>
		/// <param name="mapping">受信命令映射。</param>
		/// <param name="source">获准的 HTTP 来源修订。</param>
		/// <param name="approvalId">批准标识。</param>
		/// <param name="client">设有 HTTPS 目录根地址的受控客户端。</param>
		/// <param name="shared">共享数据集引用及修订。</param>
		/// <param name="binder">对本次映射的命令描述生成的共享绑定器。</param>
		/// <param name="digest">已核实的共享原件和私有批准资料摘要。</param>
		/// <param name="siteId">本次受信的站点编号。</param>
		/// <param name="allowLive">是否明确允许实时读取，默认为否。</param>
		public Binding(Mapping mapping, QueryCatalog.Source source, string approvalId, HttpClient client, RevisionReference shared,
			SharedDatasetBinder binder, Checksum digest, uint? siteId = null, bool allowLive = false) :
			this(mapping, source, client, siteId, allowLive)
		{
			ArgumentNullException.ThrowIfNull(binder);

			if(binder.Target != mapping.Descriptor || digest.Name != "SHA256" || digest.Value.Length != 32)
				throw new ArgumentException(Properties.Resources.Http_Binding_Message, nameof(binder));

			this.Entry = QueryCatalog.Entry.ForShared(shared, source, approvalId, new QueryRequest.Command(mapping.QualifiedName), binder, this.Digest(digest));
		}

		private Binding(Mapping mapping, QueryCatalog.Source source, HttpClient client, uint? siteId, bool allowLive)
		{
			ArgumentNullException.ThrowIfNull(source);
			this.Mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));
			this.Client = client ?? throw new ArgumentNullException(nameof(client));
			this.SiteId = siteId;
			this.Root = client.BaseAddress ?? throw new ArgumentException(Properties.Resources.Http_Binding_Message, nameof(client));

			if(source.Driver != "http" || !mapping.Fixed && !allowLive || mapping.CheckSite != siteId.HasValue ||
				this.Root.Scheme != Uri.UriSchemeHttps || this.Root.Query.Length != 0 || this.Root.Fragment.Length != 0 ||
				this.Root.UserInfo.Length != 0 || !this.Root.AbsolutePath.EndsWith('/') || this.Root.AbsoluteUri.Length > 1024)
				throw new ArgumentException(Properties.Resources.Http_Binding_Message);
		}
		#endregion

		#region 公共属性
		/// <summary>获取应交给本次查询目录的批准项。</summary>
		public QueryCatalog.Entry Entry { get; } = null!;
		internal Mapping Mapping { get; }
		internal HttpClient Client { get; }
		internal uint? SiteId { get; }
		internal Uri Root { get; }
		#endregion

		#region 内部方法
		// 整个文件和服务根均参与固定依据，站点与授权材料只属于本次业务作用域。
		private Checksum Digest(Checksum shared = default)
		{
			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			hash.AppendData(this.Mapping.Digest.Value.Span);
			hash.AppendData(shared.Value.Span);
			hash.AppendData(Encoding.UTF8.GetBytes(this.Root.AbsoluteUri));
			return new("SHA256", hash.GetHashAndReset());
		}

		internal string BuildPath(ImmutableArray<QueryBinder.Argument> inputs)
		{
			var parameters = this.Mapping.Descriptor.Parameters;
			var values = new string?[parameters.Length];
			int next = 0;

			for(int i = 0; i < parameters.Length; i++)
			{
				if(next < inputs.Length && inputs[next].Parameter == parameters[i])
					values[i] = Format(inputs[next++]);
				else if(!parameters[i].CanOmit)
					throw new InvalidOperationException(Properties.Resources.Http_Binding_Message);
			}

			if(next != inputs.Length)
				throw new InvalidOperationException(Properties.Resources.Http_Binding_Message);

			var path = new StringBuilder(this.Mapping.Path).Append('?');

			foreach(var (name, literal, index) in this.Mapping.Query)
			{
				var value = literal ?? values[index];
				if(value == null)
					continue;

				path.Append(name).Append('=').Append(Uri.EscapeDataString(value)).Append('&');
				if(path.Length > 8192)
					throw new InvalidDataException(Properties.Resources.Http_Limit_Message);
			}

			return path.ToString();
		}

		private static string Format(QueryBinder.Argument argument) => argument.Value switch
		{
			string text when text.Length <= 2048 => text,
			long number => number.ToString(CultureInfo.InvariantCulture),
			decimal number => number.ToString(argument.Parameter.Scale.HasValue ? "F" + argument.Parameter.Scale : null, CultureInfo.InvariantCulture),
			bool flag => flag ? "true" : "false",
			DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
			DateTimeOffset instant => instant.ToString("O", CultureInfo.InvariantCulture),
			_ => throw new InvalidDataException(Properties.Resources.Http_Binding_Message),
		};

		public override string ToString() => this.Mapping.QualifiedName;
		#endregion
	}
	#endregion
}
