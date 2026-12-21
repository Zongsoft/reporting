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

using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data.Drivers;

/// <summary>一次执行中单个命名查询的只读输入。预检和打开使用同一个实例。</summary>
public sealed class QueryContext
{
	#region 构造函数
	private readonly ImmutableArray<QueryBinder.Argument> _inputs;

	internal QueryContext(DatasetDefinition dataset, QueryCatalog.Entry entry,
		ImmutableArray<QueryBinder.Argument> arguments, ImmutableArray<QueryBinder.Argument> inputs)
	{
		this.Name = dataset.Name;
		this.Schema = dataset.Schema;
		this.Entry = entry;
		this.Arguments = arguments;
		_inputs = inputs;
	}
	#endregion

	#region 公共属性
	/// <summary>获取报表中的数据集名称。</summary>
	public string Name { get; }
	/// <summary>获取固定的来源身份。</summary>
	public QueryCatalog.Source Source => this.Entry.Source;
	/// <summary>获取批准编号。</summary>
	public string ApprovalId => this.Entry.ApprovalId;
	/// <summary>获取批准的执行请求。</summary>
	public QueryRequest Request => this.Entry.Request;
	/// <summary>获取公开查询描述。</summary>
	public QueryDescriptor Descriptor => this.Entry.Descriptor;
	/// <summary>获取按公开形参顺序排列的实参。</summary>
	public ImmutableArray<QueryBinder.Argument> Arguments { get; }
	/// <summary>获取当前报表期望的结果结构。</summary>
	public ResultSchema Schema { get; }
	internal QueryCatalog.Entry Entry { get; }
	#endregion

	#region 公共方法
	/// <summary>由当前目录中实际选中的批准项取得已准备的命令实参。</summary>
	public ImmutableArray<QueryBinder.Argument> GetInputs(QueryCatalog.Entry entry)
	{
		if(!ReferenceEquals(entry, this.Entry))
			throw new InvalidOperationException(Properties.Resources.Query_WrongEntry_Message);

		return _inputs;
	}

	public override string ToString() => this.Name;
	#endregion
}
