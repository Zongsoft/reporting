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
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Definitions;

partial class SharedDatasetDefinition
{
	/// <summary>分步编辑共享数据集。每次构造时检查本地声明，命令目标及授权规则由宿主另行核验。</summary>
	public sealed class Builder
	{
		#region 构造函数
		internal Builder(string name, string title, ResultSchema? schema = null)
		{
			this.Name = DefinitionUtility.Name(name);
			this.Title = title;
			this.Parameters = [];
			this.Arguments = [];
			this.Fields = schema == null ? [] : [.. schema.Fields];
		}

		internal Builder(SharedDatasetDefinition definition)
		{
			this.Name = definition.Name;
			this.Title = definition.Title;
			this.Source = definition.Binding.Source;
			this.Driver = definition.Binding.Driver;
			this.Request = definition.Binding.Request;
			this.Parameters = [.. definition.Descriptor.Parameters];
			this.Arguments = [.. definition.Binding.Arguments];
			this.Fields = [.. definition.Descriptor.Schema.Fields];
		}
		#endregion

		#region 公共属性
		/// <summary>获取数据集名称。</summary>
		public string Name { get; }
		/// <summary>获取或设置显示标题。</summary>
		public string Title { get; set; }
		/// <summary>获取或设置逻辑来源引用。</summary>
		public string? Source { get; set; }
		/// <summary>获取或设置期望的驱动名。</summary>
		public string? Driver { get; set; }
		/// <summary>获取或设置底层请求。</summary>
		public QueryRequest? Request { get; set; }
		/// <summary>获取可编辑的公开形参列表。</summary>
		public IList<QueryDescriptor.Parameter> Parameters { get; }
		/// <summary>获取可编辑的命令输入规则列表。</summary>
		public IList<Argument> Arguments { get; }
		/// <summary>获取可编辑的结果字段列表。</summary>
		public IList<ResultField> Fields { get; }
		#endregion

		#region 编辑方法
		/// <summary>设置底层查询，保留现有形参、规则和字段。</summary>
		/// <param name="source">逻辑来源引用。</param>
		/// <param name="driver">期望的驱动名。</param>
		/// <param name="request">底层查询请求。</param>
		/// <returns>当前构造器。</returns>
		public Builder From(string source, string driver, QueryRequest request)
		{
			DefinitionUtility.Reference(source);
			DefinitionUtility.Name(driver);
			ArgumentNullException.ThrowIfNull(request);

			this.Source = source;
			this.Driver = driver;
			this.Request = request;
			return this;
		}

		/// <summary>追加公开形参并映射到同名命令目标。</summary>
		/// <param name="parameter">公开形参。</param>
		/// <returns>当前构造器。</returns>
		public Builder Map(QueryDescriptor.Parameter parameter)
		{
			ArgumentNullException.ThrowIfNull(parameter);
			return this.Map(parameter.Name, parameter);
		}

		/// <summary>追加公开形参及对应的命令输入规则。</summary>
		/// <param name="name">命令目标形参名。</param>
		/// <param name="parameter">公开形参。</param>
		/// <returns>当前构造器。</returns>
		public Builder Map(string name, QueryDescriptor.Parameter parameter)
		{
			ArgumentNullException.ThrowIfNull(parameter);
			var argument = new Argument.Parameter(name, parameter.Name);
			this.Parameters.Add(parameter);
			this.Arguments.Add(argument);
			return this;
		}

		/// <summary>追加固定输入，不向报表开放此命令目标。</summary>
		/// <param name="name">命令目标形参名。</param>
		/// <param name="type">固定输入的标量类型。</param>
		/// <param name="value">值或显式空值。</param>
		/// <returns>当前构造器。</returns>
		public Builder Constant(string name, FieldType type, object? value)
		{
			this.Arguments.Add(new Argument.Constant(name, type, value));
			return this;
		}

		/// <summary>追加由受信宿主提供的输入。</summary>
		/// <param name="name">命令目标形参名。</param>
		/// <param name="key">宿主规则的逻辑键。</param>
		/// <returns>当前构造器。</returns>
		public Builder FromHost(string name, string key)
		{
			this.Arguments.Add(new Argument.Host(name, key));
			return this;
		}

		/// <summary>明确省略命令目标。</summary>
		/// <param name="name">命令目标形参名。</param>
		/// <returns>当前构造器。</returns>
		public Builder Omit(string name)
		{
			this.Arguments.Add(new Argument.Omitted(name));
			return this;
		}

		/// <summary>追加结果字段。</summary>
		/// <param name="field">字段声明。</param>
		/// <returns>当前构造器。</returns>
		public Builder Field(ResultField field)
		{
			ArgumentNullException.ThrowIfNull(field);
			this.Fields.Add(field);
			return this;
		}

		/// <summary>按命令目标名精确查找一条输入规则。列表调整后应重新查找。</summary>
		/// <param name="name">命令目标形参名。</param>
		/// <returns>当前列表中从零开始的位置。</returns>
		/// <exception cref="KeyNotFoundException">目标尚未绑定。</exception>
		/// <exception cref="InvalidOperationException">存在同名目标。</exception>
		public int GetArgumentIndex(string name)
		{
			ArgumentNullException.ThrowIfNull(name);
			int index = -1;

			for(int i = 0; i < this.Arguments.Count; i++)
			{
				if(this.Arguments[i]?.Name != name)
					continue;

				if(index >= 0)
					throw new InvalidOperationException(string.Format(Properties.Resources.Query_DuplicateArgument_Message, name));

				index = i;
			}

			return index >= 0 ? index : throw new KeyNotFoundException(string.Format(Properties.Resources.Query_MissingParameter_Message, name));
		}
		#endregion

		#region 构造方法
		/// <summary>检查声明并生成独立的只读定义，保留当前编辑状态。</summary>
		/// <returns>已冻结的共享数据集定义。</returns>
		/// <exception cref="SharedDatasetDefinitionException">声明缺失或冲突。</exception>
		public SharedDatasetDefinition Build() => this.TryBuild(out var definition, out var diagnostics) ?
			definition : throw new SharedDatasetDefinitionException(diagnostics);

		/// <summary>检查结构和公开形参的一对一映射，不访问业务来源。</summary>
		/// <param name="definition">成功时为新的只读定义，失败时为空。</param>
		/// <param name="diagnostics">按声明顺序排列的诊断，成功时为空数组。</param>
		/// <returns>成功构造时为真。</returns>
		public bool TryBuild([NotNullWhen(true)] out SharedDatasetDefinition? definition, out ImmutableArray<ReportDiagnostic> diagnostics)
		{
			var issues = ImmutableArray.CreateBuilder<ReportDiagnostic>();
			if(!DefinitionUtility.IsLabel(this.Title))
				issues.Add(ReportDiagnostic.Factory.Title());

			var parameters = this.CheckParameters(issues);
			var source = this.Source;
			var driver = this.Driver;
			var request = this.Request;

			if(!DefinitionUtility.IsReference(source))
				issues.Add(ReportDiagnostic.Factory.Required("Binding.Source"));

			if(!DefinitionUtility.IsName(driver))
				issues.Add(ReportDiagnostic.Factory.Required("Binding.Driver"));

			if(request == null)
				issues.Add(ReportDiagnostic.Factory.Required("Binding.Request"));
			else if(request is QueryRequest.TableOrView && this.Arguments.Count != 0)
				issues.Add(ReportDiagnostic.Factory.TableArguments("Binding.Arguments"));

			this.CheckArguments(parameters, issues);
			this.CheckFields(issues);

			diagnostics = issues.DrainToImmutable();
			definition = source == null || driver == null || request == null || ReportDiagnostic.HasErrors(diagnostics) ?
				null : new(this, new(source, driver, request, [.. this.Arguments]));

			return definition != null;
		}
		#endregion

		#region 私有方法
		private Dictionary<string, int> CheckParameters(ImmutableArray<ReportDiagnostic>.Builder issues)
		{
			var names = new Dictionary<string, int>(this.Parameters.Count, StringComparer.Ordinal);

			for(int i = 0; i < this.Parameters.Count; i++)
			{
				var parameter = this.Parameters[i];

				if(parameter == null)
					issues.Add(ReportDiagnostic.Factory.Required($"Descriptor.Parameters[{i}]"));
				else if(!names.TryAdd(parameter.Name, i))
					issues.Add(ReportDiagnostic.Factory.Duplicate($"Descriptor.Parameters[{i}].Name", $"Descriptor.Parameters[{names[parameter.Name]}].Name"));
			}

			return names;
		}

		private void CheckArguments(Dictionary<string, int> parameters, ImmutableArray<ReportDiagnostic>.Builder issues)
		{
			var targets = new Dictionary<string, int>(this.Arguments.Count, StringComparer.Ordinal);
			var uses = new int[this.Parameters.Count];
			Array.Fill(uses, -1);

			for(int i = 0; i < this.Arguments.Count; i++)
			{
				var argument = this.Arguments[i];

				if(argument == null)
				{
					issues.Add(ReportDiagnostic.Factory.Required($"Binding.Arguments[{i}]"));
					continue;
				}

				if(!targets.TryAdd(argument.Name, i))
					issues.Add(ReportDiagnostic.Factory.Duplicate($"Binding.Arguments[{i}].Name", $"Binding.Arguments[{targets[argument.Name]}].Name"));

				if(argument is not Argument.Parameter mapping)
					continue;

				if(!parameters.TryGetValue(mapping.ParameterName, out var position))
					issues.Add(ReportDiagnostic.Factory.Parameter($"Binding.Arguments[{i}].ParameterName"));
				else if(uses[position] >= 0)
					issues.Add(ReportDiagnostic.Factory.Duplicate($"Binding.Arguments[{i}].ParameterName", $"Binding.Arguments[{uses[position]}].ParameterName"));
				else
					uses[position] = i;
			}

			//同名声明只报告一次未使用，关联位置始终指向最早的公开形参。
			for(int i = 0; i < this.Parameters.Count; i++)
			{
				if(uses[i] < 0 && this.Parameters[i] is { } parameter && parameters[parameter.Name] == i)
					issues.Add(ReportDiagnostic.Factory.UnusedParameter($"Descriptor.Parameters[{i}].Name"));
			}
		}

		private void CheckFields(ImmutableArray<ReportDiagnostic>.Builder issues)
		{
			if(this.Fields.Count == 0)
				issues.Add(ReportDiagnostic.Factory.Required("Descriptor.Schema.Fields"));

			var names = new Dictionary<string, int>(this.Fields.Count, StringComparer.Ordinal);

			for(int i = 0; i < this.Fields.Count; i++)
			{
				var field = this.Fields[i];
				var path = $"Descriptor.Schema.Fields[{i}]";

				if(field == null)
				{
					issues.Add(ReportDiagnostic.Factory.Required(path));
					continue;
				}

				if(!DefinitionUtility.IsName(field.Name))
					issues.Add(ReportDiagnostic.Factory.Required(path + ".Name"));
				else if(!names.TryAdd(field.Name, i))
					issues.Add(ReportDiagnostic.Factory.Duplicate(path + ".Name", $"Descriptor.Schema.Fields[{names[field.Name]}].Name"));

				if(!DefinitionUtility.IsLabel(field.Label))
					issues.Add(ReportDiagnostic.Factory.Required(path + ".Label"));

				if(!Enum.IsDefined(field.Type))
					issues.Add(ReportDiagnostic.Factory.Contract(path + ".Type"));

				if(!Enum.IsDefined(field.Role))
					issues.Add(ReportDiagnostic.Factory.Contract(path + ".Role"));

				var error = ResultSchema.CheckPrecision(field.Type, field.Precision, field.Scale);
				if(error == ResultSchema.PrecisionError.None)
					continue;

				var member = error switch
				{
					ResultSchema.PrecisionError.NotDecimal when !field.Precision.HasValue => nameof(ResultField.Scale),
					ResultSchema.PrecisionError.MissingScale or ResultSchema.PrecisionError.ScaleExceedsPrecision => nameof(ResultField.Scale),
					_ => nameof(ResultField.Precision),
				};

				string related = error == ResultSchema.PrecisionError.ScaleExceedsPrecision ? nameof(ResultField.Precision) : nameof(ResultField.Type);
				issues.Add(ReportDiagnostic.Factory.FieldPrecision($"{path}.{member}", $"{path}.{related}", error));
			}
		}
		#endregion

		#region 重写方法
		public override string ToString() => this.Name;
		#endregion
	}
}
