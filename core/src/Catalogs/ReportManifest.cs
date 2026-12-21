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

using Zongsoft.Common;
using Zongsoft.Reporting.Runtime;

namespace Zongsoft.Reporting.Catalogs;

/// <summary>描述当前发布稿的归属、正文摘要以及编译时实际使用的固定依赖。</summary>
public sealed partial class ReportManifest
{
	#region 构造函数
	private ReportManifest(Guid workspaceId, string reportId, int publicationVersion, string engineVersion, Checksum definitionDigest,
		Checksum dependencyDigest, ImmutableArray<Dependency> dependencies, ImmutableArray<Use> uses)
	{
		try
		{
			ReportPublisher.ValidateIdentity(workspaceId, reportId);
		}
		catch(ArgumentException)
		{
			throw Invalid();
		}

		if(publicationVersion <= 0 || !Valid(engineVersion, 64) || !Valid(definitionDigest) || !Valid(dependencyDigest))
			throw Invalid();

		this.WorkspaceId = workspaceId;
		this.ReportId = reportId;
		this.PublicationVersion = publicationVersion;
		this.EngineVersion = engineVersion;
		this.DefinitionDigest = Copy(definitionDigest);
		this.Dependencies = dependencies;
		this.Uses = uses;
		this.DependencyDigest = this.Compute();

		if(this.DependencyDigest != dependencyDigest)
			throw new InvalidDataException(Properties.Resources.Manifest_Digest_Message);
	}
	#endregion

	#region 公共属性
	/// <summary>获取所属工作区标识。</summary>
	public Guid WorkspaceId { get; }
	/// <summary>获取工作区内的报表标识。</summary>
	public string ReportId { get; }
	/// <summary>获取本次发布的正整数序号。</summary>
	public int PublicationVersion { get; }
	/// <summary>获取解释本稿的引擎语义版本。</summary>
	public string EngineVersion { get; }
	/// <summary>获取原始文件字节的 SHA256 摘要。</summary>
	public Checksum DefinitionDigest { get; }
	/// <summary>获取固定依赖与有序使用关系的 SHA256 摘要。</summary>
	public Checksum DependencyDigest { get; }
	/// <summary>获取按种类、标识和修订排序的唯一依赖。</summary>
	public ImmutableArray<Dependency> Dependencies { get; }
	/// <summary>获取按编译时声明顺序排列的使用关系。</summary>
	public ImmutableArray<Use> Uses { get; }
	#endregion

	#region 还原方法
	/// <summary>从持久化的当前发布稿还原清单，重新核实依赖结构和摘要。</summary>
	/// <param name="workspaceId">工作区标识。</param>
	/// <param name="reportId">报表标识。</param>
	/// <param name="publicationVersion">发布序号。</param>
	/// <param name="engineVersion">引擎语义版本。</param>
	/// <param name="definitionDigest">原始文件的预期摘要，由正文读取方核实。</param>
	/// <param name="dependencyDigest">发布时保存的依赖及使用关系摘要。</param>
	/// <param name="dependencies">本次发布的全部唯一依赖，输入顺序不限。</param>
	/// <param name="uses">按发布时的连续序号排列的全部使用关系。</param>
	/// <returns>校验通过的清单。此操作不授予发布或执行权限。</returns>
	/// <exception cref="InvalidDataException">清单不完整、超限或依赖摘要不符。</exception>
	public static ReportManifest Restore(Guid workspaceId, string reportId, int publicationVersion, string engineVersion,
		Checksum definitionDigest, Checksum dependencyDigest, ImmutableArray<Dependency> dependencies, ImmutableArray<Use> uses)
	{
		if(dependencies.IsDefault || uses.IsDefault)
			throw Invalid();

		CheckCount(dependencies.Length, uses.Length);

		// 外部仓储可以从数组映射出只读视图，不能借用其底层缓冲区。
		var items = ImmutableArray.CreateBuilder<Dependency>(dependencies.Length);

		foreach(var item in dependencies)
			items.Add(item ?? throw Invalid());

		items.Sort(Compare);
		return new(workspaceId, reportId, publicationVersion, engineVersion, definitionDigest, dependencyDigest,
			items.MoveToImmutable(), ImmutableArray.Create(uses.AsSpan()));
	}
	#endregion

	#region 发布与复核
	internal static ReportManifest Create(ReportPublisher.State state, string engineVersion, ReportPlan plan)
	{
		ArgumentNullException.ThrowIfNull(state);
		ArgumentNullException.ThrowIfNull(plan);
		int version = checked(state.PublicationVersion + 1);
		CheckCount(plan.Dependencies.Length, plan.Uses.Length);

		var dependencies = ImmutableArray.CreateBuilder<Dependency>(plan.Dependencies.Length);
		foreach(var dependency in plan.Dependencies)
			dependencies.Add(new(KeyOf(dependency), dependency.Digest));

		var uses = ImmutableArray.CreateBuilder<Use>(plan.Uses.Length);
		foreach(var (name, target) in plan.Uses)
			uses.Add(new(target.Kind == ReportCompiler.Kind.Resource ? ["Resources", name] : [name], KeyOf(target)));

		return new(state.WorkspaceId, state.ReportId, version, engineVersion, state.DraftDigest, plan.DependencyDigest,
			dependencies.MoveToImmutable(), uses.MoveToImmutable());
	}

	// 仅比较编译发现的事实。正文、发布身份、引擎版本和权限由调用方独立核实。
	internal bool Matches(ReportPlan plan)
	{
		ArgumentNullException.ThrowIfNull(plan);
		if(this.DependencyDigest != plan.DependencyDigest || this.Dependencies.Length != plan.Dependencies.Length || this.Uses.Length != plan.Uses.Length)
			return false;

		for(int i = 0; i < this.Dependencies.Length; i++)
		{
			var item = this.Dependencies[i];
			var actual = plan.Dependencies[i];
			if(item.Identity != KeyOf(actual) || item.Digest != actual.Digest)
				return false;
		}

		for(int i = 0; i < this.Uses.Length; i++)
		{
			var use = this.Uses[i];
			var (name, target) = plan.Uses[i];

			if(use.Target != KeyOf(target) || use.Path[^1] != name ||
				(target.Kind == ReportCompiler.Kind.Resource ? use.Path.Length != 2 || use.Path[0] != "Resources" : use.Path.Length != 1))
				return false;
		}

		return true;
	}

	private static Key KeyOf(ReportCompiler.Requirement item) => new((Kind)item.Kind, item.Id, item.Revision);
	#endregion

	#region 重写方法
	public override string ToString() => $"{this.WorkspaceId:N}/{this.ReportId}@{this.PublicationVersion}";
	#endregion

	#region 嵌套类型
	/// <summary>标识当前引擎支持的依赖种类，编码值用于持久化与规范摘要。</summary>
	public enum Kind : byte
	{
		/// <summary>查询批准。</summary>
		Query = 1,
		/// <summary>计算函数。</summary>
		Function = 2,
		/// <summary>报表资源。</summary>
		Resource = 3,
	}

	/// <summary>标识一项外部依赖。批准本身即为固定身份，函数和资源使用正修订号。</summary>
	public readonly struct Key : IEquatable<Key>
	{
		/// <summary>创建依赖键。</summary>
		/// <param name="kind">依赖种类。</param>
		/// <param name="id">区分大小写的逻辑标识或批准标识。</param>
		/// <param name="revision">函数或资源的正修订号。查询批准留空。</param>
		public Key(Kind kind, string id, int? revision = null)
		{
			if(kind is not (Kind.Query or Kind.Function or Kind.Resource))
				throw new ArgumentOutOfRangeException(nameof(kind));
			if(!Valid(id, 256))
				throw new ArgumentException(Properties.Resources.Manifest_Invalid_Message, nameof(id));
			if(kind == Kind.Query ? revision.HasValue : revision is null or <= 0)
				throw new ArgumentOutOfRangeException(nameof(revision));

			this.Kind = kind;
			this.Id = id;
			this.Revision = revision;
		}

		/// <summary>获取依赖种类。</summary>
		public Kind Kind { get; }
		/// <summary>获取依赖标识。</summary>
		public string Id { get; }
		/// <summary>获取修订号。</summary>
		public int? Revision { get; }

		public bool Equals(Key other) => this.Kind == other.Kind && this.Id == other.Id && this.Revision == other.Revision;
		public override bool Equals(object? obj) => obj is Key other && this.Equals(other);
		public override int GetHashCode() => HashCode.Combine(this.Kind, this.Id, this.Revision);
		public override string ToString() => this.Revision.HasValue ? $"{this.Kind}/{this.Id}@{this.Revision}" : $"{this.Kind}/{this.Id}";

		/// <summary>比较两个依赖键是否相等。</summary>
		/// <param name="left">左侧依赖键。</param>
		/// <param name="right">右侧依赖键。</param>
		/// <returns>种类、标识和修订均相同时返回真。</returns>
		public static bool operator ==(Key left, Key right) => left.Equals(right);

		/// <summary>比较两个依赖键是否不同。</summary>
		/// <param name="left">左侧依赖键。</param>
		/// <param name="right">右侧依赖键。</param>
		/// <returns>种类、标识或修订不同时返回真。</returns>
		public static bool operator !=(Key left, Key right) => !left.Equals(right);
	}

	/// <summary>已使用的固定依赖及其内容依据。</summary>
	public sealed class Dependency
	{
		/// <summary>记录一项依赖。</summary>
		/// <param name="identity">依赖键。</param>
		/// <param name="digest">依赖内容的 SHA256 摘要。</param>
		public Dependency(Key identity, Checksum digest)
		{
			if(identity.Id == null)
				throw new ArgumentException(Properties.Resources.Manifest_Invalid_Message, nameof(identity));
			if(!Valid(digest))
				throw new ArgumentException(Properties.Resources.Manifest_Invalid_Message, nameof(digest));

			this.Identity = identity;
			this.Digest = Copy(digest);
		}

		/// <summary>获取依赖键。</summary>
		public Key Identity { get; }
		/// <summary>获取依赖内容摘要。</summary>
		public Checksum Digest { get; }

		public override string ToString() => this.Identity.ToString();
	}

	/// <summary>一处本地声明与固定目标之间的关系。</summary>
	public sealed class Use
	{
		/// <summary>复制原始路径分段，保留段内的标点。</summary>
		/// <param name="path">非空的分段路径。</param>
		/// <param name="target">本处引用的依赖键。</param>
		public Use(ImmutableArray<string> path, Key target)
		{
			if(target.Id == null)
				throw new ArgumentException(Properties.Resources.Manifest_Invalid_Message, nameof(target));
			if(path.IsDefaultOrEmpty || path.Length > MAXIMUM_DEPTH)
				throw new ArgumentException(Properties.Resources.Manifest_Invalid_Message, nameof(path));

			this.Path = ImmutableArray.Create(path.AsSpan());
			this.Target = target;
			this.Size = Measure(this.Path);
		}

		/// <summary>获取分段路径。</summary>
		public ImmutableArray<string> Path { get; }
		/// <summary>获取引用的固定依赖键。</summary>
		public Key Target { get; }
		internal int Size { get; }

		public override string ToString() => $"{this.Target} [{this.Path.Length}]";
	}
	#endregion
}
