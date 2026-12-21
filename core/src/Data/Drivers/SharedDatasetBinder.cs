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

using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data.Drivers;

/// <summary>将已核实的共享入口编译为只读绑定器，按来源目标顺序生成单次查询实参。</summary>
public sealed partial class SharedDatasetBinder
{
	#region 私有变量
	private readonly ImmutableArray<Slot> _slots;
	private readonly int _constants;
	#endregion

	#region 构造函数
	private SharedDatasetBinder(SharedDatasetDefinition definition, QueryDescriptor target, ImmutableArray<HostRule> rules,
		ImmutableArray<Slot> slots, int constants)
	{
		this.Source = definition.Binding.Source;
		this.Driver = definition.Binding.Driver;
		this.Request = definition.Binding.Request;
		this.Descriptor = definition.Descriptor;
		this.Target = target;
		this.Rules = rules;
		_slots = slots;
		_constants = constants;
	}
	#endregion

	#region 公共属性
	/// <summary>获取向报表公开的查询契约。</summary>
	public QueryDescriptor Descriptor { get; }
	/// <summary>获取来源请求的目标契约。</summary>
	public QueryDescriptor Target { get; }
	/// <summary>获取按来源目标顺序排列的固定宿主规则。</summary>
	public ImmutableArray<HostRule> Rules { get; }
	internal string Source { get; }
	internal string Driver { get; }
	internal QueryRequest Request { get; }
	#endregion

	#region 发布检查
	/// <summary>检查共享声明的目标覆盖、值域和输出结构，生成不可变的位置表。</summary>
	/// <param name="definition">待批准的共享定义。</param>
	/// <param name="target">宿主按确切来源与请求解析的命令描述。</param>
	/// <param name="rules">宿主为本次候选选定的固定规则。</param>
	/// <param name="binder">检查成功时返回可复用的绑定器。</param>
	/// <param name="diagnostics">按声明顺序生成的诊断。</param>
	/// <returns>所有目标均已匹配且契约兼容时返回真。</returns>
	public static bool TryCreate(SharedDatasetDefinition definition, QueryDescriptor target, ReadOnlySpan<HostRule> rules,
		[NotNullWhen(true)] out SharedDatasetBinder? binder, out ImmutableArray<ReportDiagnostic> diagnostics)
	{
		ArgumentNullException.ThrowIfNull(definition);
		ArgumentNullException.ThrowIfNull(target);

		var errors = ImmutableArray.CreateBuilder<ReportDiagnostic>();
		var inputs = Index(definition.Descriptor);
		var targets = Index(target);
		var providers = new Dictionary<string, int>(rules.Length, StringComparer.Ordinal);

		for(int i = 0; i < rules.Length; i++)
		{
			if(rules[i] == null || !providers.TryAdd(rules[i].Output.Name, i))
				errors.Add(ReportDiagnostic.Factory.Contract("Binding.Arguments", $"Rules[{i}]"));
		}

		var slots = new Slot[target.Parameters.Length];
		int constants = 0;

		for(int i = 0; i < definition.Binding.Arguments.Length; i++)
		{
			var argument = definition.Binding.Arguments[i];
			var path = $"Binding.Arguments[{i}]";

			if(!targets.Remove(argument.Name, out int index))
			{
				errors.Add(ReportDiagnostic.Factory.Target(path + ".Name"));
				continue;
			}

			var parameter = target.Parameters[index];
			var related = $"Descriptor.Parameters[{index}]";

			switch(argument)
			{
				case SharedDatasetDefinition.Argument.Parameter mapping:
					// 公开参数与声明已由共享定义保证一一对应。
					int position = inputs[mapping.ParameterName];
					if(!AcceptsAll(parameter, definition.Descriptor.Parameters[position]))
						errors.Add(ReportDiagnostic.Factory.Contract($"Descriptor.Parameters[{position}]", related));

					slots[index] = new(Kind.Input, position);
					break;
				case SharedDatasetDefinition.Argument.Host host:
					if(!providers.Remove(argument.Name, out int rule) || rules[rule].Key != host.Key ||
						rules[rule].Output.Nullable || rules[rule].Output.CanOmit || !AcceptsAll(parameter, rules[rule].Output))
						errors.Add(ReportDiagnostic.Factory.Contract(path + ".Key", related));
					else
						slots[index] = new(Kind.Host, rule);

					break;
				case SharedDatasetDefinition.Argument.Constant constant:
					if(parameter.Type != constant.Type || !parameter.Accepts(constant.Value))
						errors.Add(ReportDiagnostic.Factory.Contract(path + ".Value", related));
					else
					{
						slots[index] = new(Kind.Constant, constant: new(parameter, constant.Value));
						constants++;
					}

					break;
				case SharedDatasetDefinition.Argument.Omitted:
					if(!parameter.CanOmit)
						errors.Add(ReportDiagnostic.Factory.Contract(path, related));

					slots[index] = new(Kind.Omitted);
					break;
			}
		}

		foreach(int position in providers.Values)
			errors.Add(ReportDiagnostic.Factory.Contract("Binding.Arguments", $"Rules[{position}]"));

		var ordered = ImmutableArray.CreateBuilder<HostRule>(rules.Length);

		for(int i = 0; i < slots.Length; i++)
		{
			if(targets.ContainsKey(target.Parameters[i].Name))
				errors.Add(ReportDiagnostic.Factory.Contract("Binding.Arguments", $"Descriptor.Parameters[{i}]"));
			else if(slots[i].Kind == Kind.Host)
			{
				var rule = rules[slots[i].Index];
				slots[i] = new(Kind.Host, ordered.Count);
				ordered.Add(rule);
			}
		}

		if(QueryBinder.GetSchemaMismatch(definition.Descriptor.Schema, target.Schema) is { } suffix)
			errors.Add(ReportDiagnostic.Factory.Schema("Descriptor.Schema" + suffix));

		diagnostics = errors.DrainToImmutable();
		binder = diagnostics.IsEmpty ? new(definition, target, ordered.MoveToImmutable(), [.. slots], constants) : null;
		return binder != null;
	}

	private static Dictionary<string, int> Index(QueryDescriptor descriptor)
	{
		var result = new Dictionary<string, int>(descriptor.Parameters.Length, StringComparer.Ordinal);

		for(int i = 0; i < descriptor.Parameters.Length; i++)
			result.Add(descriptor.Parameters[i].Name, i);

		return result;
	}

	private static bool AcceptsAll(QueryDescriptor.Parameter target, QueryDescriptor.Parameter input) =>
		input.Type == target.Type && (!input.Nullable || target.Nullable) && (!input.CanOmit || target.CanOmit) &&
		(!target.Length.HasValue || input.Length <= target.Length) &&
		(!target.Precision.HasValue || input.Scale <= target.Scale && input.Precision - input.Scale <= target.Precision - target.Scale);
	#endregion

	#region 运行绑定
	/// <summary>将公开实参、固定值与本次宿主值绑定到来源形参，保留缺席和显式空值的区别。</summary>
	/// <param name="arguments">按当前公开描述绑定的有序实参。</param>
	/// <param name="values">与当前绑定器规则逐一对应的本次受信值。</param>
	/// <returns>按目标顺序排列的命令实参。</returns>
	public ImmutableArray<QueryBinder.Argument> Bind(ImmutableArray<QueryBinder.Argument> arguments, ReadOnlySpan<HostValue> values = default)
	{
		var parameters = this.Descriptor.Parameters;
		if(arguments.IsDefault || arguments.Length > parameters.Length)
			throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(arguments));
		if(values.Length != this.Rules.Length)
			throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(values));

		// 仅当存在缺席项时才维护实际位置，租用的数组只保存整数。
		int[]? buffer = null;
		Span<int> positions = arguments.Length == parameters.Length ? default : parameters.Length <= 64 ?
			stackalloc int[parameters.Length] : (buffer = ArrayPool<int>.Shared.Rent(parameters.Length)).AsSpan(0, parameters.Length);

		try
		{
			int next = 0;

			for(int i = 0; i < parameters.Length; i++)
			{
				var parameter = parameters[i];

				if(next < arguments.Length && ReferenceEquals(arguments[next]?.Parameter, parameter))
				{
					if(!parameter.Accepts(arguments[next].Value))
						throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(arguments));
					if(!positions.IsEmpty)
						positions[i] = next;

					next++;
				}
				else if(parameter.CanOmit && !positions.IsEmpty)
					positions[i] = -1;
				else
					throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(arguments));
			}

			if(next != arguments.Length)
				throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(arguments));

			var result = ImmutableArray.CreateBuilder<QueryBinder.Argument>(checked(arguments.Length + values.Length + _constants));

			for(int i = 0; i < _slots.Length; i++)
			{
				var slot = _slots[i];
				var target = this.Target.Parameters[i];
				object? value;

				switch(slot.Kind)
				{
					case Kind.Input:
						int index = positions.IsEmpty ? slot.Index : positions[slot.Index];
						if(index < 0)
							continue;

						value = arguments[index].Value;
						break;
					case Kind.Host:
						var host = values[slot.Index];
						CheckHostValue(this.Rules[slot.Index], host);
						value = host.Value;
						break;
					case Kind.Constant:
						result.Add(slot.Constant!);
						continue;
					case Kind.Omitted:
						continue;
					default:
						throw new InvalidOperationException(Properties.Resources.Query_InvalidTarget_Message);
				}

				if(!target.Accepts(value))
					throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, slot.Kind == Kind.Host ? nameof(values) : nameof(arguments));

				result.Add(new(target, value));
			}

			return result.MoveToImmutable();
		}
		finally
		{
			if(buffer != null)
				ArrayPool<int>.Shared.Return(buffer);
		}
	}

	internal static void CheckHostValue(HostRule rule, HostValue value)
	{
		if(!ReferenceEquals(rule, value.Rule) || value.Value == null || !rule.Output.Accepts(value.Value))
			throw new ArgumentException(Properties.Resources.Query_InvalidTarget_Message, nameof(value));
	}

	public override string ToString() => $"{this.Descriptor} -> {this.Target}";
	#endregion

	#region 嵌套类型
	private enum Kind : byte { Input = 1, Constant = 2, Host = 3, Omitted = 4 }

	private readonly struct Slot(Kind kind, int index = -1, QueryBinder.Argument? constant = null)
	{
		internal Kind Kind { get; } = kind;
		internal int Index { get; } = index;
		internal QueryBinder.Argument? Constant { get; } = constant;
	}

	/// <summary>指定一个来源目标获准使用的宿主规则修订与输出约束。</summary>
	public sealed class HostRule
	{
		/// <summary>创建宿主规则的只读描述。</summary>
		/// <param name="key">逻辑用途键。</param>
		/// <param name="revision">固定的规则修订。</param>
		/// <param name="output">宿主承诺的目标名、标量类型与范围。</param>
		public HostRule(string key, int revision, QueryDescriptor.Parameter output)
		{
			this.Key = DefinitionUtility.Name(key);
			this.Revision = DefinitionUtility.Positive(revision);
			this.Output = output ?? throw new ArgumentNullException(nameof(output));
		}

		/// <summary>获取逻辑用途键。</summary>
		public string Key { get; }
		/// <summary>获取规则修订。</summary>
		public int Revision { get; }
		/// <summary>获取承诺的输出契约。</summary>
		public QueryDescriptor.Parameter Output { get; }

		public override string ToString() => $"{this.Output.Name}@{this.Revision}";
	}

	/// <summary>本次调用中由受信宿主准备的非空标量及其规则身份。</summary>
	public readonly struct HostValue
	{
		/// <summary>将标量与批准项中的规则关联。</summary>
		/// <param name="rule">本次装配的规则对象。</param>
		/// <param name="value">本次规则值。</param>
		public HostValue(HostRule rule, object value)
		{
			this.Rule = rule ?? throw new ArgumentNullException(nameof(rule));
			this.Value = value ?? throw new ArgumentNullException(nameof(value));
		}

		/// <summary>获取本次装配的规则。</summary>
		public HostRule Rule { get; }
		/// <summary>获取本次值。</summary>
		public object Value { get; }

		public override string ToString() => this.Rule?.ToString() ?? string.Empty;
	}
	#endregion
}
