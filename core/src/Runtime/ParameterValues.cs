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

using System.Globalization;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Runtime;

/// <summary>保存单次运行的参数值，区分缺失和显式空值。</summary>
public sealed class ParameterValues
{
	#region 私有变量
	private readonly Dictionary<string, object?> _inputs = new(StringComparer.Ordinal);
	private readonly ReportDefinition.NamedCollection<ReportDefinition.Parameter>? _parameters;
	private readonly int _defaultCount;
	#endregion

	#region 构造函数
	private ParameterValues(ReportDefinition.NamedCollection<ReportDefinition.Parameter> parameters,
		IReadOnlyDictionary<string, object?> inputs, string argumentName)
	{
		ArgumentNullException.ThrowIfNull(parameters);
		ArgumentNullException.ThrowIfNull(inputs);

		_parameters = parameters;

		foreach(var pair in inputs)
		{
			if(!parameters.TryGetValue(pair.Key, out var parameter))
				throw new ArgumentException(Properties.Resources.Parameter_Unknown_Message, argumentName);

			var binding = new ParameterBinding(parameter.Name, parameter.Type, parameter.Nullable);
			_inputs.Add(pair.Key, ConvertValue(binding, pair.Value, argumentName));
		}

		foreach(var parameter in parameters)
		{
			if(_inputs.ContainsKey(parameter.Name))
				continue;

			if(parameter.Required)
				throw new ArgumentException(string.Format(Properties.Resources.Parameter_Required_Message, parameter.Name), argumentName);

			if(parameter.HasDefaultValue)
				_defaultCount++;
		}
	}

	/// <summary>按宿主声明校验并复制已提供的标量。完整报表参数请使用 <see cref="Bind"/>。</summary>
	/// <param name="bindings">本次运行允许使用的参数声明，标识区分大小写且不得重复。</param>
	/// <param name="values">调用方提供的值。未声明的输入会被忽略。</param>
	public ParameterValues(IEnumerable<ParameterBinding> bindings, IReadOnlyDictionary<string, object?> values)
	{
		ArgumentNullException.ThrowIfNull(bindings);
		ArgumentNullException.ThrowIfNull(values);

		var declarations = new Dictionary<string, ParameterBinding>(StringComparer.Ordinal);

		foreach(var binding in bindings)
		{
			ArgumentNullException.ThrowIfNull(binding);
			ArgumentException.ThrowIfNullOrWhiteSpace(binding.Name);

			if(!Enum.IsDefined(binding.Type) || !declarations.TryAdd(binding.Name, binding))
				throw new ArgumentException(string.Format(Properties.Resources.Parameter_InvalidBinding_Message, binding.Name), nameof(bindings));
		}

		// 逐项读取输入，避免调用方的比较器改变名称匹配规则。
		foreach(var pair in values)
		{
			if(!declarations.TryGetValue(pair.Key, out var binding))
				continue;

			_inputs.Add(pair.Key, ConvertValue(binding, pair.Value, nameof(values)));
		}
	}
	#endregion

	#region 公共方法
	/// <summary>按报表声明绑定运行输入。拒绝未知参数并仅为缺失的可选参数应用默认值。</summary>
	/// <param name="parameters">报表中全部参数的声明。</param>
	/// <param name="inputs">调用方显式提交的标量值。</param>
	/// <returns>独立于调用方输入的运行参数。</returns>
	public static ParameterValues Bind(ReportDefinition.NamedCollection<ReportDefinition.Parameter> parameters, IReadOnlyDictionary<string, object?> inputs) =>
		new(parameters, inputs, nameof(inputs));

	/// <summary>按区分大小写的名称查找已绑定的参数。</summary>
	/// <param name="name">报表参数名称。</param>
	/// <param name="value">绑定的值。参数缺失或已显式绑定为空时均为 <c>null</c>。</param>
	/// <returns>存在该参数的绑定值时为 <c>true</c>，包括显式空值。</returns>
	public bool TryGetValue(string name, out object? value)
	{
		if(_inputs.TryGetValue(name, out value))
			return true;

		if(_parameters == null || !_parameters.TryGetValue(name, out var parameter) || !parameter.HasDefaultValue)
			return false;

		value = parameter.DefaultValue;
		return true;
	}
	#endregion

	#region 内部方法
	// 只复用同一份声明的绑定结果。跨版本校验时，旧版默认值不能视为用户显式提交的输入。
	internal ParameterValues BindTo(ReportDefinition.NamedCollection<ReportDefinition.Parameter> parameters, string argumentName) =>
		ReferenceEquals(_parameters, parameters) ? this : new(parameters, _inputs, argumentName);
	#endregion

	#region 私有方法
	private static object? ConvertValue(ParameterBinding binding, object? value, string parameter)
	{
		if(binding.Type == FieldType.Date && value is string text &&
			DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
			return date;

		if(value is null ? !binding.Nullable : !ScalarValue.Matches(binding.Type, value))
			throw new ArgumentException(string.Format(Properties.Resources.Parameter_InvalidValue_Message, binding.Name), parameter);

		return value;
	}
	#endregion

	#region 重写方法
	public override string ToString() => $"Parameters[{_inputs.Count + _defaultCount}]";
	#endregion
}
