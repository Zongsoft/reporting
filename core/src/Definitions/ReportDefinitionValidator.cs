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

namespace Zongsoft.Reporting.Definitions;

/// <summary>在不连接外部服务的情况下检查报表的引用、计算依赖及设计尺寸。</summary>
public static class ReportDefinitionValidator
{
	#region 公共方法
	/// <summary>依照声明顺序检查一份已构造的报表。</summary>
	/// <param name="definition">待检查的报表定义。</param>
	/// <returns>只读的语义诊断集合。检查不改变定义。</returns>
	public static ImmutableArray<ReportDiagnostic> Validate(ReportDefinition definition)
	{
		ArgumentNullException.ThrowIfNull(definition);
		var diagnostics = ImmutableArray.CreateBuilder<ReportDiagnostic>();

		for(int i = 0; i < definition.Datasets.Count; i++)
			ValidateBinding(definition, i, diagnostics);

		for(int i = 0; i < definition.Calculations.Count; i++)
			ValidateCalculation(definition, i, diagnostics);

		ValidateBand(definition, definition.Sections[0], definition.ReportHeader, "ReportHeader", diagnostics);

		for(int i = 0; i < definition.Sections.Count; i++)
		{
			var section = definition.Sections[i];
			var path = $"Sections[{i}]";

			if(section.Body.Height > GetHeight(section))
				diagnostics.Add(ReportDiagnostic.Factory.Page(path + ".Body.Height", path + ".Page"));

			ValidateBand(definition, section, section.PageHeader, path + ".PageHeader", diagnostics);
			ValidateBand(definition, section, section.Body, path + ".Body", diagnostics);
			ValidateBand(definition, section, section.PageFooter, path + ".PageFooter", diagnostics);
		}

		ValidateBand(definition, definition.Sections[^1], definition.ReportFooter, "ReportFooter", diagnostics);
		return diagnostics.ToImmutable();
	}
	#endregion

	#region 数据绑定
	internal static void ValidateBinding(ReportDefinition definition, int index, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		var binding = definition.Datasets[index].Binding;
		var path = $"Datasets[{index}].Binding";

		if(binding is DatasetBinding.Query query)
		{
			if(definition.Sources.IndexOf(query.SourceName) < 0)
				diagnostics.Add(ReportDiagnostic.Factory.Source(path + ".SourceName"));

			if(query.Request is QueryRequest.TableOrView && !query.Arguments.IsEmpty)
				diagnostics.Add(ReportDiagnostic.Factory.TableArguments(path + ".Arguments"));
		}

		var arguments = binding.GetArguments();

		for(int i = 0; i < arguments.Length; i++)
		{
			var location = $"{path}.Arguments[{i}].ParameterName";
			var position = definition.Parameters.IndexOf(arguments[i].ParameterName);

			if(position < 0)
				diagnostics.Add(ReportDiagnostic.Factory.Parameter(location));
			else if(definition.Parameters[position] is { Required: false, HasDefaultValue: false })
				diagnostics.Add(ReportDiagnostic.Factory.OptionalMapping(location, $"Parameters[{position}]"));
		}
	}

	private static void ValidateCalculation(ReportDefinition definition, int index, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		var calculation = definition.Calculations[index];
		var path = $"Calculations[{index}]";
		var types = new FieldType?[calculation.Keys.Length];

		for(int i = 0; i < calculation.Inputs.Length; i++)
		{
			var input = calculation.Inputs[i];
			var location = $"{path}.Inputs[{i}].ResultName";
			var position = definition.Calculations.IndexOf(input.ResultName);

			if(position >= index || !definition.TryGetResultSchema(input.ResultName, out var schema))
			{
				diagnostics.Add(ReportDiagnostic.Factory.InputOrder(location, position < 0 ? null : $"Calculations[{position}].Name"));
				continue;
			}

			for(int j = 0; j < calculation.Keys.Length; j++)
			{
				if(!schema.TryGetField(calculation.Keys[j].Field, out var field) || (types[j].HasValue && types[j] != field.Type))
					diagnostics.Add(ReportDiagnostic.Factory.Field($"{path}.Keys[{j}].Field", location));
				else
					types[j] = field.Type;
			}

			for(int j = 0; j < calculation.Measures.Length; j++)
			{
				var measure = calculation.Measures[j];
				ValidateField(schema, measure.Field, measure.Aggregate, $"{path}.Measures[{j}].Field", diagnostics, location);
			}
		}
	}
	#endregion

	#region 区段布局
	private static long GetHeight(ReportDefinition.Section section) =>
		(long)section.Page.Height - section.Page.MarginTop - section.Page.MarginBottom - (section.PageHeader?.Height ?? 0) - (section.PageFooter?.Height ?? 0);

	private static void ValidateBand(ReportDefinition definition, ReportDefinition.Section section, ReportDefinition.Band? band,
		string path, ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		if(band == null)
			return;

		// 报表头和报表尾可以与正文分处不同页面，各自必须能放入完整的页内内容区。
		if((band == definition.ReportHeader || band == definition.ReportFooter) && band.Height > GetHeight(section))
			diagnostics.Add(ReportDiagnostic.Factory.Page(path + ".Height"));

		var width = section.Page.Width - section.Page.MarginLeft - section.Page.MarginRight;

		for(int i = 0; i < band.Items.Count; i++)
		{
			var item = band.Items[i];

			if((long)item.Box.X + item.Box.Width > width || (long)item.Box.Y + item.Box.Height > band.Height)
				diagnostics.Add(ReportDiagnostic.Factory.Box($"{path}.Items[{i}].Box"));

			ValidateComponent(definition, item, path, i, diagnostics);
		}
	}

	private static void ValidateComponent(ReportDefinition definition, ComponentDefinition item, string band, int index,
		ImmutableArray<ReportDiagnostic>.Builder diagnostics)
	{
		string? path = null;

		switch(item)
		{
			case ComponentDefinition.Image image:
				if(definition.Resources.IndexOf(image.ResourceName) < 0)
					diagnostics.Add(ReportDiagnostic.Factory.Resource(GetPath() + ".ResourceName"));

				break;
			case ComponentDefinition.Card card:
				if(Resolve(card.ResultName) is { } cardSchema)
					ValidateField(cardSchema, card.Field, card.Aggregate, GetPath() + ".Field", diagnostics);

				break;
			case ComponentDefinition.Chart chart:
				if(Resolve(chart.ResultName) is { } chartSchema)
				{
					ValidateField(chartSchema, chart.Category, null, GetPath() + ".Category", diagnostics);
					ValidateField(chartSchema, chart.Measure, chart.Aggregate, GetPath() + ".Measure", diagnostics);
				}

				break;
			case ComponentDefinition.Table table:
				if(table.Columns.Sum(column => (long)column.Width) > table.Box.Width)
					diagnostics.Add(ReportDiagnostic.Factory.ColumnWidth(GetPath() + ".Columns"));

				if(Resolve(table.ResultName) is not { } schema)
					break;

				if(table.GroupBy != null)
					ValidateField(schema, table.GroupBy, null, GetPath() + ".GroupBy", diagnostics);

				for(int i = 0; i < table.Columns.Length; i++)
				{
					var column = table.Columns[i];
					ValidateField(schema, column.Field, column.Total, $"{GetPath()}.Columns[{i}].Field", diagnostics);
				}

				break;
		}

		// 线条、文本框和有效的图片引用无须分配组件路径。多个字段共用同一前缀。
		string GetPath() => path ??= $"{band}.Items[{index}]";

		ResultSchema? Resolve(string name)
		{
			if(definition.TryGetResultSchema(name, out var schema))
				return schema;

			diagnostics.Add(ReportDiagnostic.Factory.Result(GetPath() + ".ResultName"));
			return null;
		}
	}

	private static void ValidateField(ResultSchema schema, string name, AggregateFunction? aggregate, string path,
		ImmutableArray<ReportDiagnostic>.Builder diagnostics, string? related = null)
	{
		if(!schema.TryGetField(name, out var field))
			diagnostics.Add(ReportDiagnostic.Factory.Field(path, related));
		else if(aggregate is AggregateFunction.Sum or AggregateFunction.Average && field.Type is not (FieldType.Int64 or FieldType.Decimal))
			diagnostics.Add(ReportDiagnostic.Factory.Aggregate(path, related));
	}
	#endregion
}
