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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Runtime;

public static partial class ReportCompiler
{
	#region 计算绑定
	internal static ImmutableArray<ReportPlan.Input> BindCalculation(ReportDefinition definition, int index,
		Dependencies.Function function, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		var calculation = definition.Calculations[index];
		var path = $"Calculations[{index}]";
		var start = diagnostics.Count;

		//按签名次序保存声明位置，诊断仍指向原文件的输入顺序。
		var declarations = new int[function.Inputs.Length];
		Array.Fill(declarations, -1);

		for(int i = 0; i < calculation.Inputs.Length; i++)
		{
			var alias = calculation.Inputs[i].Alias;
			int role = 0;

			while(role < function.Inputs.Length && function.Inputs[role].Alias != alias)
				role++;

			if(role == function.Inputs.Length)
				diagnostics.Add(ReportDiagnostic.Factory.Contract($"{path}.Inputs[{i}].Alias"));
			else
				declarations[role] = i;
		}

		if(calculation.Inputs.Length < declarations.Length)
			diagnostics.Add(ReportDiagnostic.Factory.Contract(path + ".Inputs"));

		ValidateArguments(calculation, function, path, diagnostics);
		var inputs = ImmutableArray.CreateBuilder<ReportPlan.Input>(declarations.Length);

		if(diagnostics.Count == start)
		{
			for(int i = 0; i < declarations.Length; i++)
			{
				int declaration = declarations[i];
				var source = calculation.Inputs[declaration].ResultName;
				var location = $"{path}.Inputs[{declaration}].ResultName";
				var result = definition.Datasets.IndexOf(source);
				ResultSchema schema;
				string origin;

				if(result >= 0)
				{
					schema = definition.Datasets[result].Schema;
					origin = $"Datasets[{result}]";
				}
				else
				{
					var previous = definition.Calculations.IndexOf(source);

					//前向、循环和未解析的输入由离线校验报告。
					if(previous < 0 || previous >= index)
						return [];

					result = definition.Datasets.Count + previous;
					schema = definition.Calculations[previous].Schema;
					origin = $"Calculations[{previous}]";
				}

				var role = function.Inputs[i];

				foreach(var field in role.Schema.Fields)
				{
					int column = schema.IndexOf(field.Name);

					if(column < 0)
						diagnostics.Add(ReportDiagnostic.Factory.Contract(origin + ".Schema.Fields", location));
					else if(GetFieldMismatch(field, schema.Fields[column]) is { } property)
						diagnostics.Add(ReportDiagnostic.Factory.Contract($"{origin}.Schema.Fields[{column}].{property}", location));
				}

				if(diagnostics.Count == start)
				{
					inputs.Add(new(role.Alias, result,
						[.. function.Keys.Select(key => schema.IndexOf(key.Field))],
						[.. function.Measures.Select(measure => schema.IndexOf(measure.Field))]));
				}
			}
		}

		ValidateOutput(calculation.Schema, function.Schema, path, diagnostics);
		return diagnostics.Count == start ? inputs.MoveToImmutable() : [];
	}
	#endregion

	#region 签名检查
	private static void ValidateArguments(ReportDefinition.Calculation calculation, Dependencies.Function function,
		string path, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		if(calculation.Keys.Length != function.Keys.Length)
			diagnostics.Add(ReportDiagnostic.Factory.Contract(path + ".Keys"));

		for(int i = 0; i < Math.Min(calculation.Keys.Length, function.Keys.Length); i++)
		{
			if(calculation.Keys[i].Field != function.Keys[i].Field)
				diagnostics.Add(ReportDiagnostic.Factory.Contract($"{path}.Keys[{i}].Field"));
		}

		if(calculation.Measures.Length != function.Measures.Length)
			diagnostics.Add(ReportDiagnostic.Factory.Contract(path + ".Measures"));

		for(int i = 0; i < Math.Min(calculation.Measures.Length, function.Measures.Length); i++)
		{
			if(calculation.Measures[i].Field != function.Measures[i].Field)
				diagnostics.Add(ReportDiagnostic.Factory.Contract($"{path}.Measures[{i}].Field"));

			if(calculation.Measures[i].Aggregate != function.Measures[i].Aggregate)
				diagnostics.Add(ReportDiagnostic.Factory.Contract($"{path}.Measures[{i}].Aggregate"));
		}
	}

	private static void ValidateOutput(ResultSchema actual, ResultSchema expected, string path, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		if(actual.Fields.Length != expected.Fields.Length)
		{
			diagnostics.Add(ReportDiagnostic.Factory.Contract(path + ".Schema.Fields"));
			return;
		}

		for(int i = 0; i < actual.Fields.Length; i++)
		{
			if(GetFieldMismatch(expected.Fields[i], actual.Fields[i]) is { } property)
				diagnostics.Add(ReportDiagnostic.Factory.Contract($"{path}.Schema.Fields[{i}].{property}"));
		}
	}

	//标签由报表作者决定，执行时保留声明的完整结构。
	internal static string? GetFieldMismatch(ResultField expected, ResultField actual)
	{
		if(actual.Name != expected.Name)
			return nameof(ResultField.Name);
		if(actual.Type != expected.Type)
			return nameof(ResultField.Type);
		if(actual.Nullable != expected.Nullable)
			return nameof(ResultField.Nullable);
		if(actual.Role != expected.Role)
			return nameof(ResultField.Role);
		if(actual.Precision != expected.Precision)
			return nameof(ResultField.Precision);
		if(actual.Scale != expected.Scale)
			return nameof(ResultField.Scale);

		return null;
	}
	#endregion
}
