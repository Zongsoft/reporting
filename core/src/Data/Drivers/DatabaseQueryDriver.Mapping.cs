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

using System.Data;
using System.Data.Common;
using System.Collections.Immutable;

using Zongsoft.Common;
using Zongsoft.Data.Metadata;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data.Drivers;

partial class DatabaseQueryDriver
{
	#region 固定映射
	/// <summary>从已审核的命令元数据保存指定方言、命令参数及列序，不保留可改写的映射对象。</summary>
	public sealed class Mapping
	{
		/// <summary>固定一个只读文本命令。所有物理参数必须显式指定取值来源。</summary>
		/// <param name="command">宿主从受信映射取得的命名命令。</param>
		/// <param name="dialect">命令登记的实际数据库方言。</param>
		/// <param name="parameters">物理形参名到逻辑形参名的映射。空引用表示要求宿主按物理名提供非空值。</param>
		/// <param name="columns">按结果字段顺序排列的物理列名。</param>
		public Mapping(IDataCommand command, string dialect, IReadOnlyDictionary<string, string?> parameters, IEnumerable<string> columns)
		{
			ArgumentNullException.ThrowIfNull(command);
			ArgumentException.ThrowIfNullOrWhiteSpace(dialect);
			ArgumentNullException.ThrowIfNull(parameters);
			ArgumentNullException.ThrowIfNull(columns);

			var script = command.Scriptor.GetScript(dialect);

			if(command.Type != DataCommandType.Text || command.Mutability != DataCommandMutability.None || string.IsNullOrWhiteSpace(script))
				throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(command));

			this.Name = DefinitionUtility.Reference(command.QualifiedName);
			this.Script = script;
			this.Columns = DefinitionUtility.Snapshot(columns);
			var sources = parameters.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
			var items = ImmutableArray.CreateBuilder<Parameter>(command.Parameters.Count);
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			using var hash = new ReportCompiler.DigestWriter("Database");
			hash.Text(this.Name);
			hash.Text(dialect);
			hash.Text(this.Script);
			hash.Number(command.Parameters.Count);

			foreach(var parameter in command.Parameters)
			{
				if(!DefinitionUtility.IsName(parameter.Name) || !names.Add(parameter.Name) || !string.IsNullOrEmpty(parameter.Alias) ||
					parameter.Direction != ParameterDirection.Input || parameter.Value != null || parameter.Length < 0 ||
					parameter.Type == null || !parameter.Type.Equals((Zongsoft.Data.DataType)parameter.Type.DbType) ||
					!sources.Remove(parameter.Name, out var source) || !targets.Add(source ?? parameter.Name) ||
					source != null && !DefinitionUtility.IsName(source))
					throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(parameters));

				items.Add(new(parameter.Name, parameter.Type.DbType, parameter.Length, source));
				hash.Text(parameter.Name);
				hash.Text(parameter.Type.Name);
				hash.Number(parameter.Length);
				hash.Text(source ?? string.Empty);
			}

			if(sources.Count > 0)
				throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(parameters));

			names.Clear();
			hash.Number(this.Columns.Length);

			foreach(var column in this.Columns)
			{
				if(string.IsNullOrWhiteSpace(column) || !names.Add(column))
					throw new ArgumentException(Properties.Resources.Query_SchemaMismatch_Message, nameof(columns));

				hash.Text(column);
			}

			this.Parameters = items.MoveToImmutable();
			this.Digest = hash.Content();
		}

		/// <summary>获取命令限定名。</summary>
		public string Name { get; }
		/// <summary>获取构造查询批准项时使用的私有映射摘要。</summary>
		public Checksum Digest { get; }
		internal string Script { get; }
		internal ImmutableArray<string> Columns { get; }
		internal ImmutableArray<Parameter> Parameters { get; }

		public override string ToString() => this.Name;
	}

	internal sealed class Parameter(string name, DbType type, int length, string? source)
	{
		internal string Name { get; } = name;
		internal DbType Type { get; } = type;
		internal int Length { get; } = length;
		internal string? Source { get; } = source;

		internal bool Accepts(QueryDescriptor.Parameter parameter) => !parameter.CanOmit && this.Type switch
		{
			DbType.String => parameter.Type == FieldType.String && (this.Length == 0 || parameter.Length <= this.Length),
			DbType.Int64 => parameter.Type == FieldType.Int64,
			DbType.Boolean => parameter.Type == FieldType.Boolean,
			DbType.Decimal => parameter.Type == FieldType.Decimal,
			DbType.Date => parameter.Type == FieldType.Date,
			DbType.DateTimeOffset => parameter.Type == FieldType.Instant,
			_ => false,
		};

		internal bool AcceptsHost(object? value) => this.Type switch
		{
			DbType.String => value is string text && !string.IsNullOrWhiteSpace(text) && (this.Length == 0 || text.Length <= this.Length),
			DbType.Int64 => value is long,
			DbType.Boolean => value is bool,
			DbType.Decimal => value is decimal,
			DbType.Date => value is DateOnly,
			DbType.DateTime => value is DateTime { Kind: DateTimeKind.Utc },
			DbType.DateTimeOffset => value is DateTimeOffset,
			_ => false,
		};
	}
	#endregion

	#region 本次执行
	/// <summary>将本次有效的来源与系统参数绑定到一项固定批准。业务授权另由查询宿主确认。</summary>
	public sealed class Binding
	{
		/// <summary>核对固定批准及物理映射，复制本次必须由宿主提供的值。</summary>
		/// <param name="entry">本次查询目录中的确切批准项，私有摘要必须来自指定映射。</param>
		/// <param name="mapping">已批准的命令映射。</param>
		/// <param name="createConnection">每次返回此来源的一条新建、未打开的独占连接。</param>
		/// <param name="verify">在打开连接前后分别核对实际提供程序、目标和固定来源。</param>
		/// <param name="values">仅包含映射要求由宿主提供的物理参数，禁止覆盖逻辑形参。</param>
		/// <param name="timeout">命令超时秒数，必须为正。</param>
		public Binding(QueryCatalog.Entry entry, Mapping mapping, Func<DbConnection> createConnection,
			Func<QueryCatalog.Source, DbConnection, bool> verify, IReadOnlyDictionary<string, object>? values = null, int timeout = 30)
		{
			this.Entry = entry ?? throw new ArgumentNullException(nameof(entry));
			this.Mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));
			this.CreateConnection = createConnection ?? throw new ArgumentNullException(nameof(createConnection));
			this.Verify = verify ?? throw new ArgumentNullException(nameof(verify));
			this.Timeout = DefinitionUtility.Positive(timeout);

			if(!createConnection.HasSingleTarget || !verify.HasSingleTarget)
				throw new ArgumentException(Properties.Resources.Dataset_SingleTarget_Message);

			if(entry.Source.Driver != "Database" || entry.Request is not QueryRequest.Command { ResultIndex: 0 } request || request.Name != mapping.Name)
				throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(entry));

			var expected = entry.Shared == null ?
				QueryCatalog.Entry.ForQuery(entry.Source, entry.ApprovalId, request, entry.Descriptor, mapping.Digest) :
				QueryCatalog.Entry.ForShared(entry.Shared, entry.Source, entry.ApprovalId, request, entry.Binder!, mapping.Digest);
			var target = entry.Binder?.Target ?? entry.Descriptor;

			if(expected.Dependency.Requirement.Digest != entry.Dependency.Requirement.Digest || mapping.Columns.Length != target.Schema.Fields.Length)
				throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(mapping));

			this.Values = values?.ToImmutableDictionary(StringComparer.Ordinal) ?? ImmutableDictionary<string, object>.Empty;
			this.Positions = this.Bind(target);
		}

		internal QueryCatalog.Entry Entry { get; }
		internal Mapping Mapping { get; }
		internal Func<DbConnection> CreateConnection { get; }
		internal Func<QueryCatalog.Source, DbConnection, bool> Verify { get; }
		internal int Timeout { get; }
		internal ImmutableDictionary<string, object> Values { get; }
		internal ImmutableArray<int> Positions { get; }

		private ImmutableArray<int> Bind(QueryDescriptor target)
		{
			var names = new Dictionary<string, int>(StringComparer.Ordinal);

			for(int i = 0; i < target.Parameters.Length; i++)
				names.Add(target.Parameters[i].Name, i);

			int supplied = 0;
			var positions = ImmutableArray.CreateBuilder<int>(this.Mapping.Parameters.Length);

			foreach(var parameter in this.Mapping.Parameters)
			{
				if(parameter.Source == null)
				{
					if(!this.Values.TryGetValue(parameter.Name, out var value) || !parameter.AcceptsHost(value))
						throw new UnauthorizedAccessException(Properties.Resources.Query_AccessDenied_Message);

					supplied++;
					positions.Add(-1);
				}
				else if(names.Remove(parameter.Source, out int position) && parameter.Accepts(target.Parameters[position]))
					positions.Add(position);
				else
					throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(target));
			}

			if(names.Count != 0 || supplied != this.Values.Count)
				throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message);

			return positions.MoveToImmutable();
		}

		public override string ToString() => this.Entry.ApprovalId;
	}
	#endregion
}
