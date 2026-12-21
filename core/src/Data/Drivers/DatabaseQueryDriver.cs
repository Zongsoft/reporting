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
using System.Runtime.CompilerServices;

using Zongsoft.Reporting.Runtime;

namespace Zongsoft.Reporting.Data.Drivers;

/// <summary>按受信映射执行单一结果的只读命名命令。连接、宿主值和身份核验均限本次执行。</summary>
public sealed partial class DatabaseQueryDriver : IQueryDriver
{
	#region 私有变量
	private readonly Dictionary<string, Binding> _bindings = new(StringComparer.Ordinal);
	#endregion

	#region 构造函数
	/// <summary>登记本次可用的命令及其固定来源。</summary>
	/// <param name="bindings">每个批准入口只能登记一次。</param>
	public DatabaseQueryDriver(IEnumerable<Binding> bindings)
	{
		ArgumentNullException.ThrowIfNull(bindings);

		foreach(var binding in bindings)
		{
			ArgumentNullException.ThrowIfNull(binding);
			_bindings.Add(binding.Entry.ApprovalId, binding);
		}
	}
	#endregion

	#region 公共属性
	/// <summary>获取报表查询驱动名。数据库方言由受信映射另行指定。</summary>
	public string Name => "Database";
	#endregion

	#region 查询方法
	/// <summary>核对本地批准入口、命令实参及结果映射，不创建连接。</summary>
	/// <param name="context">已授权且完成参数准备的查询上下文。</param>
	public void Validate(QueryContext context) => this.Resolve(context);

	/// <summary>建立独立的单次读取器，在首次推进时创建连接。</summary>
	/// <param name="context">通过入口授权复核的查询上下文。</param>
	/// <param name="limits">当前可用的读取限额。</param>
	/// <param name="cancellation">打开操作的取消令牌。</param>
	/// <returns>由调用方负责释放的读取器。</returns>
	public ValueTask<DatasetReader> OpenAsync(QueryContext context, DatasetReader.Limits limits, CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		var binding = this.Resolve(context);
		return ValueTask.FromResult(DatasetReader.FromAsyncRows<DbDataReader>(context.Schema, limits,
			token => ReadAsync(binding, context, token), Project));
	}

	private Binding Resolve(QueryContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		if(!_bindings.TryGetValue(context.ApprovalId, out var binding))
			throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

		var inputs = context.GetInputs(binding.Entry);
		var target = binding.Entry.Binder?.Target ?? binding.Entry.Descriptor;

		if(inputs.Length != target.Parameters.Length || QueryBinder.GetSchemaMismatch(target.Schema, context.Schema) != null)
			throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

		for(int i = 0; i < inputs.Length; i++)
		{
			if(!ReferenceEquals(inputs[i].Parameter, target.Parameters[i]) || !inputs[i].Parameter.Accepts(inputs[i].Value))
				throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(context));
		}

		return binding;
	}
	#endregion

	#region 读取方法
	private static async IAsyncEnumerable<DbDataReader> ReadAsync(Binding binding, QueryContext context,
		[EnumeratorCancellation] CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		var connection = binding.CreateConnection();

		// 工厂必须移交一条新的未打开连接。不能接管或关闭其他读取器的活动连接。
		if(connection == null || connection.State != ConnectionState.Closed)
			throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

		await using var owned = connection;

		if(!binding.Verify(context.Source, connection))
			throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

		await connection.OpenAsync(cancellation);
		cancellation.ThrowIfCancellationRequested();

		if(!binding.Verify(context.Source, connection))
			throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

		await using var command = connection.CreateCommand();
		command.CommandType = CommandType.Text;
		command.CommandText = binding.Mapping.Script;
		command.CommandTimeout = binding.Timeout;
		var inputs = context.GetInputs(binding.Entry);

		for(int i = 0; i < binding.Mapping.Parameters.Length; i++)
		{
			var mapping = binding.Mapping.Parameters[i];
			int index = binding.Positions[i];
			var value = index < 0 ? binding.Values[mapping.Name] : inputs[index].Value ?? DBNull.Value;
			var parameter = command.CreateParameter();
			parameter.ParameterName = mapping.Name;
			parameter.DbType = mapping.Type;
			parameter.Direction = ParameterDirection.Input;
			parameter.Value = value;

			if(mapping.Length > 0)
				parameter.Size = mapping.Length;

			command.Parameters.Add(parameter);
			var actual = command.Parameters[i];

			if(actual.ParameterName != mapping.Name || actual.DbType != mapping.Type || actual.Direction != ParameterDirection.Input ||
				mapping.Length > 0 && actual.Size != mapping.Length || !Equals(value, actual.Value))
				throw new InvalidOperationException(Properties.Resources.Query_InvalidTarget_Message);
		}

		if(!ReferenceEquals(connection, command.Connection) || command.CommandType != CommandType.Text || command.CommandText != binding.Mapping.Script ||
			command.CommandTimeout != binding.Timeout || command.Parameters.Count != binding.Mapping.Parameters.Length)
			throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

		cancellation.ThrowIfCancellationRequested();
		await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellation);
		CheckColumns(reader, binding.Mapping.Columns, context.Schema);

		while(await reader.ReadAsync(cancellation))
		{
			cancellation.ThrowIfCancellationRequested();
			yield return reader;
		}

		if(await reader.NextResultAsync(cancellation))
			throw new InvalidDataException(Properties.Resources.Query_SchemaMismatch_Message);
	}

	private static ImmutableArray<object?> Project(DbDataReader reader)
	{
		var values = ImmutableArray.CreateBuilder<object?>(reader.FieldCount);

		for(int i = 0; i < reader.FieldCount; i++)
		{
			var value = reader.GetValue(i);
			values.Add(value is DBNull ? null : value);
		}

		return values.MoveToImmutable();
	}

	private static void CheckColumns(DbDataReader reader, ImmutableArray<string> columns, ResultSchema schema)
	{
		if(reader.FieldCount != columns.Length || !reader.CanGetColumnSchema())
			throw new InvalidDataException(Properties.Resources.Query_SchemaMismatch_Message);

		var metadata = reader.GetColumnSchema();

		if(metadata.Count != columns.Length)
			throw new InvalidDataException(Properties.Resources.Query_SchemaMismatch_Message);

		for(int i = 0; i < columns.Length; i++)
		{
			var field = schema.Fields[i];
			var type = field.Type switch
			{
				FieldType.String => typeof(string),
				FieldType.Int64 => typeof(long),
				FieldType.Decimal => typeof(decimal),
				FieldType.Boolean => typeof(bool),
				FieldType.Date => typeof(DateOnly),
				FieldType.Instant => typeof(DateTimeOffset),
				_ => throw new InvalidDataException(Properties.Resources.Query_SchemaMismatch_Message),
			};

			if(reader.GetName(i) != columns[i] || reader.GetFieldType(i) != type || metadata[i].AllowDBNull != field.Nullable ||
				field.Type == FieldType.Decimal && (metadata[i].NumericPrecision != field.Precision || metadata[i].NumericScale != field.Scale))
				throw new InvalidDataException(Properties.Resources.Query_SchemaMismatch_Message);
		}
	}
	#endregion
}
