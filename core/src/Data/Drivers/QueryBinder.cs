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

/// <summary>按显式映射检查并提取查询入参，保留未映射与显式空值的区别。</summary>
public static class QueryBinder
{
	#region 投影方法
	/// <summary>按本地查询声明提取参数值，不校验目标描述。</summary>
	/// <param name="query">本地查询。</param>
	/// <param name="parameters">运行参数。</param>
	/// <returns>以查询入参名称为键的只读映射。</returns>
	public static ImmutableDictionary<string, object?> ProjectQuery(DatasetBinding.Query query, ParameterValues parameters)
	{
		ArgumentNullException.ThrowIfNull(query);

		if(query.Request is QueryRequest.TableOrView && !query.Arguments.IsEmpty)
			throw new ArgumentException(Properties.Resources.Query_TableArguments_Message, nameof(query));

		return Project(query.Arguments, parameters);
	}

	/// <summary>按共享数据集声明提取公开入参的值，不校验目标描述。</summary>
	/// <param name="shared">固定的共享数据集修订及映射。</param>
	/// <param name="parameters">运行参数。</param>
	/// <returns>以共享修订的公开入参名称为键的只读映射。</returns>
	public static ImmutableDictionary<string, object?> ProjectShared(DatasetBinding.Shared shared, ParameterValues parameters)
	{
		ArgumentNullException.ThrowIfNull(shared);
		return Project(shared.Arguments, parameters);
	}
	#endregion

	#region 绑定方法
	/// <summary>按报表声明绑定输入，对照查询描述检查映射，按目标顺序生成带类型的实参。</summary>
	/// <param name="definition">报表定义。</param>
	/// <param name="datasetName">本地数据集名称。</param>
	/// <param name="descriptor">本次请求或共享修订的目标描述。</param>
	/// <param name="parameters">本次运行的报表参数。宿主提供的局部参数将按当前报表的全部声明重新检查。</param>
	/// <returns>按目标顺序排列的实参，未映射的可选项不占条目。</returns>
	public static ImmutableArray<Argument> Bind(ReportDefinition definition, string datasetName, QueryDescriptor descriptor, ParameterValues parameters)
	{
		ArgumentNullException.ThrowIfNull(parameters);
		var index = GetDatasetIndex(definition, datasetName, descriptor);

		if(index < 0)
			throw new ArgumentException(Properties.Resources.Definition_Unresolved_Message, nameof(datasetName));

		var diagnostics = Check(definition, index, descriptor, out var mappings);

		if(ReportDiagnostic.GetError(diagnostics) is { } error)
			throw new ArgumentException(error.ToString(), nameof(descriptor));

		return Bind(definition, descriptor, mappings, parameters);
	}

	// 调用方已核实本次描述的固定身份。始终从本次描述获取目标对象，不能沿用编译时的形参。
	internal static ImmutableArray<Argument> Bind(ReportDefinition definition, QueryDescriptor descriptor,
		ImmutableArray<(int Target, int Parameter)> mappings, ParameterValues parameters)
	{
		var bound = parameters.BindTo(definition.Parameters, nameof(parameters));
		var values = ImmutableArray.CreateBuilder<Argument>(mappings.Length);

		foreach(var mapping in mappings)
		{
			var target = descriptor.Parameters[mapping.Target];
			var value = GetValue(definition.Parameters[mapping.Parameter].Name, bound);

			if(!target.Accepts(value))
				throw new ArgumentException(string.Format(Properties.Resources.Parameter_InvalidValue_Message, target.Name), nameof(parameters));

			values.Add(new(target, value));
		}

		return values.MoveToImmutable();
	}
	#endregion

	#region 校验方法
	/// <summary>在读取业务数据之前，检查数据集的输入映射与预期结果结构。</summary>
	/// <param name="definition">报表定义。</param>
	/// <param name="datasetName">本地数据集名称。</param>
	/// <param name="descriptor">受信来源提供的查询描述。</param>
	/// <returns>声明冲突的诊断。找不到数据集时返回指向数据集集合的诊断。</returns>
	public static ImmutableArray<ReportDiagnostic> Validate(ReportDefinition definition, string datasetName, QueryDescriptor descriptor)
	{
		var index = GetDatasetIndex(definition, datasetName, descriptor);

		if(index < 0)
			return [ReportDiagnostic.Factory.Dataset()];

		return Check(definition, index, descriptor, out _);
	}

	private static int GetDatasetIndex(ReportDefinition definition, string datasetName, QueryDescriptor descriptor)
	{
		ArgumentNullException.ThrowIfNull(definition);
		ArgumentNullException.ThrowIfNull(datasetName);
		ArgumentNullException.ThrowIfNull(descriptor);
		return definition.Datasets.IndexOf(datasetName);
	}

	private static ImmutableArray<ReportDiagnostic> Check(ReportDefinition definition, int index, QueryDescriptor descriptor,
		out ImmutableArray<(int Target, int Parameter)> mappings)
	{
		var diagnostics = ImmutableArray.CreateBuilder<ReportDiagnostic>();
		ReportDefinitionValidator.ValidateBinding(definition, index, diagnostics);
		mappings = Compile(definition, index, descriptor, diagnostics);
		return diagnostics.DrainToImmutable();
	}

	// 整份定义已经离线校验。按声明顺序追加绑定诊断，按形参顺序保存有效映射。
	internal static ImmutableArray<(int Target, int Parameter)> Compile(ReportDefinition definition, int index,
		QueryDescriptor descriptor, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		var dataset = definition.Datasets[index];
		var path = $"Datasets[{index}]";

		if(dataset.Binding is DatasetBinding.Supplied)
		{
			diagnostics.Add(ReportDiagnostic.Factory.Supplied(path + ".Binding"));
			return [];
		}

		var mappings = dataset.Binding.GetArguments();
		var positions = new Dictionary<string, int>(mappings.Length, StringComparer.Ordinal);

		for(int i = 0; i < mappings.Length; i++)
		{
			var mapping = mappings[i];
			var location = $"{path}.Binding.Arguments[{i}]";

			if(!descriptor.TryGetParameter(mapping.Name, out var target))
			{
				diagnostics.Add(ReportDiagnostic.Factory.Target(location + ".Name"));
				continue;
			}

			var position = definition.Parameters.IndexOf(mapping.ParameterName);
			positions.Add(mapping.Name, position);

			if(position < 0)
				continue;

			var parameter = definition.Parameters[position];

			if(parameter.Type != target.Type || (parameter.Nullable && !target.Nullable) ||
				(parameter.HasDefaultValue && !target.Accepts(parameter.DefaultValue)))
				diagnostics.Add(ReportDiagnostic.Factory.Argument(location + ".ParameterName", $"Parameters[{position}]"));
		}

		var result = ImmutableArray.CreateBuilder<(int Target, int Parameter)>(positions.Count);

		for(int i = 0; i < descriptor.Parameters.Length; i++)
		{
			var target = descriptor.Parameters[i];

			if(positions.TryGetValue(target.Name, out int position))
			{
				// 已有映射但源参数不存在时，离线校验已定位错误，无需再报告缺失形参。
				if(position >= 0)
					result.Add((i, position));
			}
			else if(!target.CanOmit)
				diagnostics.Add(ReportDiagnostic.Factory.MissingArgument(path + ".Binding.Arguments", $"Descriptor.Parameters[{i}]"));
		}

		if(GetSchemaMismatch(dataset.Schema, descriptor.Schema) != null)
			diagnostics.Add(ReportDiagnostic.Factory.Schema(path + ".Schema"));

		return result.DrainToImmutable();
	}

	// 两段查询绑定均允许调整显示标签和字段角色，列序及技术约束必须完全一致。
	internal static string? GetSchemaMismatch(ResultSchema expected, ResultSchema actual)
	{
		if(expected.Fields.Length != actual.Fields.Length)
			return ".Fields";

		for(int i = 0; i < expected.Fields.Length; i++)
		{
			var field = expected.Fields[i];
			var other = actual.Fields[i];

			if(field.Name != other.Name)
				return $".Fields[{i}].Name";
			if(field.Type != other.Type)
				return $".Fields[{i}].Type";
			if(field.Nullable != other.Nullable)
				return $".Fields[{i}].Nullable";
			if(field.Precision != other.Precision)
				return $".Fields[{i}].Precision";
			if(field.Scale != other.Scale)
				return $".Fields[{i}].Scale";
		}

		return null;
	}
	#endregion

	#region 私有方法
	private static ImmutableDictionary<string, object?> Project(ImmutableArray<QueryArgument> arguments, ParameterValues parameters)
	{
		ArgumentNullException.ThrowIfNull(parameters);
		return arguments.ToImmutableDictionary(argument => argument.Name, argument => GetValue(argument.ParameterName, parameters), StringComparer.Ordinal);
	}

	private static object? GetValue(string name, ParameterValues parameters) =>
		parameters.TryGetValue(name, out var value) ? value :
			throw new ArgumentException(string.Format(Properties.Resources.Query_MissingParameter_Message, name), nameof(parameters));
	#endregion

	#region 嵌套类型
	/// <summary>表示一项实际传入的查询参数，显式空值仍保留目标类型。</summary>
	public sealed class Argument
	{
		internal Argument(QueryDescriptor.Parameter parameter, object? value)
		{
			this.Parameter = parameter;
			this.Value = value;
		}

		/// <summary>获取目标形参。</summary>
		public QueryDescriptor.Parameter Parameter { get; }
		/// <summary>获取已通过目标约束检查的值。</summary>
		public object? Value { get; }

		public override string ToString() => this.Parameter.ToString();
	}
	#endregion
}
