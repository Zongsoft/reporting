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


using System;
using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Data.Common;

// 只包装隔离进程中交给 IDataAccessor 的驱动。写入连接与 DDL 不计入读命令。
public class ReadTrace : DispatchProxy
{
	#region 驱动代理
	private IDataDriver _driver = null!;
	public Func<ValueTask>? BeforeSecond { get; set; }
	public ConcurrentQueue<string> Statements { get; } = [];

	public static ReadTrace Register(IDataDriver driver)
	{
		var proxy = Create<IDataDriver, ReadTrace>();
		var trace = (ReadTrace)proxy;
		trace._driver = driver;
		Zongsoft.Data.DataEnvironment.Drivers.Add(proxy);
		return trace;
	}

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
	{
		var result = targetMethod!.Invoke(_driver, args);
		return result is DbCommand command ? new Command(command, this) : result;
	}
	#endregion

	#region 嵌套类型
	private sealed class Command(DbCommand command, ReadTrace trace) : DbCommand
	{
		[AllowNull]
		public override string CommandText { get => command.CommandText; set => command.CommandText = value; }
		public override int CommandTimeout { get => command.CommandTimeout; set => command.CommandTimeout = value; }
		public override CommandType CommandType { get => command.CommandType; set => command.CommandType = value; }
		public override bool DesignTimeVisible { get => command.DesignTimeVisible; set => command.DesignTimeVisible = value; }
		public override UpdateRowSource UpdatedRowSource { get => command.UpdatedRowSource; set => command.UpdatedRowSource = value; }
		protected override DbConnection? DbConnection { get => command.Connection; set => command.Connection = value; }
		protected override DbTransaction? DbTransaction { get => command.Transaction; set => command.Transaction = value; }
		protected override DbParameterCollection DbParameterCollection => command.Parameters;
		protected override DbParameter CreateDbParameter() => command.CreateParameter();
		public override void Cancel() => command.Cancel();
		public override void Prepare() => command.Prepare();
		public override int ExecuteNonQuery() => throw new NotSupportedException();
		public override object? ExecuteScalar() => throw new NotSupportedException();

		protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
		{
			trace.Statements.Enqueue(command.CommandText);
			return command.ExecuteReader(behavior);
		}

		protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellation)
		{
			trace.Statements.Enqueue(command.CommandText);

			if(trace.Statements.Count == 2 && trace.BeforeSecond is { } inject)
				await inject();

			return await command.ExecuteReaderAsync(behavior, cancellation);
		}

		protected override void Dispose(bool disposing)
		{
			if(disposing)
				command.Dispose();

			base.Dispose(disposing);
		}
	}
	#endregion
}
