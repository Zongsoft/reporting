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

using System.Security.Claims;

namespace Zongsoft.Reporting.Data.Drivers;

/// <summary>通过本次业务身份下的受信数据服务执行查询。服务及身份作用域由宿主保管至读取器关闭。</summary>
public sealed partial class ServiceQueryDriver : IQueryDriver
{
	#region 私有变量
	private readonly ClaimsPrincipal _principal;
	private readonly Dictionary<string, Binding> _bindings = new(StringComparer.Ordinal);
	#endregion

	#region 构造函数
	/// <summary>将已批准的查询绑定到当前作用域的业务服务。</summary>
	/// <param name="bindings">每个批准项的固定服务调用方式。宿主负责核实服务来源及批准映射。</param>
	/// <param name="principal">宿主核实过代表关系和业务范围的实际读者，必须与服务所见的主体一致。</param>
	/// <param name="allowDeferredCancellation">仅对底层等待有独立上限且允许在途推进完成后响应取消的明细及分组服务启用。</param>
	public ServiceQueryDriver(IEnumerable<Binding> bindings, ClaimsPrincipal principal, bool allowDeferredCancellation = false)
	{
		ArgumentNullException.ThrowIfNull(bindings);
		_principal = principal ?? throw new ArgumentNullException(nameof(principal));

		foreach(var binding in bindings)
		{
			ArgumentNullException.ThrowIfNull(binding);
			if(binding.Deferred && !allowDeferredCancellation)
				throw new ArgumentException(Properties.Resources.Query_Mismatch_Message, nameof(allowDeferredCancellation));

			if(!_bindings.TryAdd(binding.Entry.ApprovalId, binding))
				throw new ArgumentException(Properties.Resources.Definition_Duplicate_Message, nameof(bindings));
		}
	}
	#endregion

	#region 公共属性
	/// <summary>获取服务驱动名称。</summary>
	public string Name => "DataService";
	#endregion

	#region 查询方法
	/// <summary>核对本地入口、主体、实参及约束，不启动服务查询。</summary>
	public void Validate(QueryContext context) => this.Resolve(context).GetCriteria(context);

	/// <summary>创建一次性读取器，首次推进才进入业务服务的授权和取数流程。</summary>
	public ValueTask<DatasetReader> OpenAsync(QueryContext context, DatasetReader.Limits limits, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(limits);
		cancellation.ThrowIfCancellationRequested();
		var binding = this.Resolve(context);
		return ValueTask.FromResult(binding.Open(context, limits, () => this.Verify(binding)));
	}
	#endregion

	#region 私有方法
	private Binding Resolve(QueryContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		if(!_bindings.TryGetValue(context.ApprovalId, out var binding))
			throw new InvalidOperationException(Properties.Resources.Query_Mismatch_Message);

		this.Verify(binding);
		var inputs = context.GetInputs(binding.Entry);
		var target = binding.Entry.Binder?.Target ?? binding.Entry.Descriptor;

		if(QueryBinder.GetSchemaMismatch(target.Schema, context.Schema) != null)
			throw new InvalidOperationException(Properties.Resources.Query_SchemaMismatch_Message);

		int index = 0;

		foreach(var parameter in target.Parameters)
		{
			if(index < inputs.Length && ReferenceEquals(inputs[index].Parameter, parameter))
			{
				if(!parameter.Accepts(inputs[index++].Value))
					throw new InvalidOperationException(Properties.Resources.Query_InvalidTarget_Message);
			}
			else if(!parameter.CanOmit)
				throw new InvalidOperationException(Properties.Resources.Query_InvalidTarget_Message);
		}

		if(index != inputs.Length)
			throw new InvalidOperationException(Properties.Resources.Query_InvalidTarget_Message);

		return binding;
	}

	private void Verify(Binding binding)
	{
		if(_principal.Identity?.IsAuthenticated != true || !ReferenceEquals(_principal, binding.Service.Principal))
			throw new UnauthorizedAccessException(Properties.Resources.Query_AccessDenied_Message);
	}
	#endregion
}
