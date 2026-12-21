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

using System.Collections;

using Zongsoft.Reporting.Data;

using Kind = Zongsoft.Reporting.Definitions.DefinitionScalar.Kind;
using Node = Zongsoft.Reporting.Definitions.DefinitionContract.Node;
using Names = Zongsoft.Reporting.Definitions.DefinitionContract.Names;
using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionReader
{
	private sealed partial class Context
	{
		#region 节点构造
		private static IList CreateList(Node node, out Dictionary<string, int>? names)
		{
			names = node == DefinitionContract.Field || node == DefinitionContract.Input || node == DefinitionContract.Argument || node == DefinitionContract.Component ?
				new Dictionary<string, int>(StringComparer.Ordinal) : null;

			return node.Name switch
			{
				nameof(DefinitionContract.Source) => new List<DataSourceDefinition>(),
				nameof(DefinitionContract.Parameter) => new List<ReportDefinition.Parameter>(),
				nameof(DefinitionContract.Dataset) => new List<DatasetDefinition>(),
				nameof(DefinitionContract.Calculation) => new List<ReportDefinition.Calculation>(),
				nameof(DefinitionContract.Resource) => new List<ReportDefinition.Resource>(),
				nameof(DefinitionContract.Section) => new List<ReportDefinition.Section>(),
				nameof(DefinitionContract.Extension) => new List<ReportDefinition.Extension>(),
				nameof(DefinitionContract.Field) => new List<ResultField>(),
				nameof(DefinitionContract.Input) => new List<ReportDefinition.Calculation.Input>(),
				nameof(DefinitionContract.Key) => new List<ReportDefinition.Calculation.Key>(),
				nameof(DefinitionContract.Measure) => new List<ReportDefinition.Calculation.Measure>(),
				nameof(DefinitionContract.Argument) => new List<QueryArgument>(),
				nameof(DefinitionContract.Component) => new List<ComponentDefinition>(),
				nameof(DefinitionContract.Column) => new List<ComponentDefinition.Table.Column>(),
				_ => throw new InvalidOperationException(),
			};
		}

		private object? Create(Scope scope, Node? parent = null)
		{
			if(scope.Node.IsChoice)
			{
				var selected = scope.Slots[scope.Selected];

				if((scope.Node == DefinitionContract.Value || scope.Node == DefinitionContract.Format) && selected.Reference is string text)
					return new ReportValue<string>.Literal(text);

				if(scope.Node == DefinitionContract.Visible && scope.Node.Members[scope.Selected].Name == Names.Literal)
					return new ReportValue<bool>.Literal(selected.Number != 0);

				return selected.Reference;
			}

			return scope.Node.Name switch
			{
				nameof(DefinitionContract.Report) => this.Build(scope),
				nameof(DefinitionContract.Parameter) => Parameter(scope),
				nameof(DefinitionContract.Source) => new DataSourceDefinition(scope.Text(Names.Name), scope.Text(Names.Driver), scope.Text(Names.Ref)),
				nameof(DefinitionContract.Dataset) => new DatasetDefinition(scope.Text(Names.Name), scope.Value<DatasetBinding>(Names.Binding),
					new ResultSchema(scope.Value<List<ResultField>>(Names.Fields))),
				nameof(DefinitionContract.Field) => new ResultField(scope.Text(Names.Name), scope.Text(Names.Label), (FieldType)scope.Number(Names.Type),
					scope.Number(Names.Nullable) != 0, (FieldRole)scope.Number(Names.Role), (byte?)scope.Optional(Names.Precision), (byte?)scope.Optional(Names.Scale)),
				nameof(DefinitionContract.Query) => new DatasetBinding.Query(scope.Text(Names.SourceName), scope.Value<QueryRequest>(Names.Request),
					scope.Optional<List<QueryArgument>>(Names.Arguments)),
				nameof(DefinitionContract.Shared) => new DatasetBinding.Shared(scope.Text(Names.Ref), scope.Number(Names.Revision), scope.Optional<List<QueryArgument>>(Names.Arguments)),
				nameof(DefinitionContract.Supplied) => new DatasetBinding.Supplied(scope.Text(Names.Slot)),
				nameof(DefinitionContract.Argument) => new QueryArgument(scope.Text(Names.Name), scope.Text(Names.ParameterName)),
				nameof(DefinitionContract.TableOrView) => new QueryRequest.TableOrView(scope.Text(Names.Name), scope.Optional<string>(Names.Schema)),
				nameof(DefinitionContract.Script) => new QueryRequest.Script(scope.Text(Names.Language), scope.Text(Names.Text)),
				nameof(DefinitionContract.Command) => new QueryRequest.Command(scope.Text(Names.Name), scope.Number(Names.ResultIndex)),
				nameof(DefinitionContract.Calculation) => new ReportDefinition.Calculation(scope.Text(Names.Name), scope.Value<RevisionReference>(Names.Function),
					scope.Value<List<ReportDefinition.Calculation.Input>>(Names.Inputs), scope.Value<List<ReportDefinition.Calculation.Key>>(Names.Keys),
					scope.Value<List<ReportDefinition.Calculation.Measure>>(Names.Measures), new ResultSchema(scope.Value<List<ResultField>>(Names.Fields))),
				nameof(DefinitionContract.Input) => new ReportDefinition.Calculation.Input(scope.Text(Names.Alias), scope.Text(Names.ResultName)),
				nameof(DefinitionContract.Key) => new ReportDefinition.Calculation.Key(scope.Text(Names.Field)),
				nameof(DefinitionContract.Measure) => new ReportDefinition.Calculation.Measure(scope.Text(Names.Field), (AggregateFunction)scope.Number(Names.Aggregate)),
				nameof(DefinitionContract.RevisionReference) => new RevisionReference(scope.Text(Names.Ref), scope.Number(Names.Revision)),
				nameof(DefinitionContract.Resource) => new ReportDefinition.Resource(scope.Text(Names.Name), scope.Text(Names.MediaType), scope.Value<RevisionReference>(Names.Asset)),
				nameof(DefinitionContract.Extension) => new ReportDefinition.Extension(scope.Text(Names.Namespace), scope.Text(Names.Name), scope.Number(Names.Revision),
					scope.Number(Names.Required) != 0, scope.Text(Names.Value)),
				nameof(DefinitionContract.Section) => new ReportDefinition.Section(scope.Text(Names.Name), scope.Value<ReportDefinition.Section.PageSettings>(Names.Page),
					scope.Value<ReportDefinition.Band>(Names.Body), scope.Optional<ReportDefinition.Band>(Names.PageHeader), scope.Optional<ReportDefinition.Band>(Names.PageFooter)),
				nameof(DefinitionContract.Page) => new ReportDefinition.Section.PageSettings(scope.Number(Names.Width), scope.Number(Names.Height),
					scope.Number(Names.MarginTop), scope.Number(Names.MarginRight), scope.Number(Names.MarginBottom), scope.Number(Names.MarginLeft)),
				nameof(DefinitionContract.Band) => new ReportDefinition.Band(scope.Number(Names.Height), scope.Value<List<ComponentDefinition>>(Names.Items)),
				nameof(DefinitionContract.Style) => new ComponentDefinition.StyleSettings(scope.Optional<string>(Names.Font), scope.Optional(Names.FontSize), scope.Optional<string>(Names.Color),
					scope.Optional<string>(Names.Background), (ComponentDefinition.Alignment?)scope.Optional(Names.Align), scope.Optional<ReportValue<string>>(Names.Format)),
				nameof(DefinitionContract.Formula) when parent == DefinitionContract.Visible => new ReportValue<bool>.Formula(scope.Text(Names.Language), scope.Text(Names.Text)),
				nameof(DefinitionContract.Formula) => new ReportValue<string>.Formula(scope.Text(Names.Language), scope.Text(Names.Text)),
				nameof(DefinitionContract.TextBox) => new ComponentDefinition.TextBox(scope.Text(Names.Name), scope.Box, scope.Value<ReportValue<string>>(Names.Value),
					scope.Optional<ComponentDefinition.StyleSettings>(Names.Style), scope.Optional<ReportValue<bool>>(Names.Visible)),
				nameof(DefinitionContract.Table) => new ComponentDefinition.Table(scope.Text(Names.Name), scope.Box, scope.Text(Names.ResultName),
					scope.Value<List<ComponentDefinition.Table.Column>>(Names.Columns), scope.Number(Names.RepeatHeader) != 0, scope.Optional<string>(Names.GroupBy),
					scope.Optional<ComponentDefinition.StyleSettings>(Names.Style), scope.Optional<ReportValue<bool>>(Names.Visible)),
				nameof(DefinitionContract.Column) => new ComponentDefinition.Table.Column(scope.Text(Names.Field), scope.Text(Names.Label), scope.Number(Names.Width),
					(AggregateFunction?)scope.Optional(Names.Total), scope.Optional<ComponentDefinition.StyleSettings>(Names.Style)),
				nameof(DefinitionContract.Card) => new ComponentDefinition.Card(scope.Text(Names.Name), scope.Box, scope.Text(Names.ResultName),
					scope.Text(Names.Field), (AggregateFunction)scope.Number(Names.Aggregate), scope.Text(Names.Label),
					scope.Optional<ComponentDefinition.StyleSettings>(Names.Style), scope.Optional<ReportValue<bool>>(Names.Visible)),
				nameof(DefinitionContract.Chart) => new ComponentDefinition.Chart(scope.Text(Names.Name), scope.Box, scope.Text(Names.ResultName),
					(ComponentDefinition.ChartKind)scope.Number(Names.Kind), scope.Text(Names.Category), scope.Text(Names.Measure),
					(AggregateFunction)scope.Number(Names.Aggregate), scope.Optional<ComponentDefinition.StyleSettings>(Names.Style), scope.Optional<ReportValue<bool>>(Names.Visible)),
				nameof(DefinitionContract.Image) => new ComponentDefinition.Image(scope.Text(Names.Name), scope.Box, scope.Text(Names.ResourceName),
					scope.Text(Names.Alt), scope.Optional<ReportValue<bool>>(Names.Visible)),
				nameof(DefinitionContract.Line) => new ComponentDefinition.Line(scope.Text(Names.Name), scope.Box, scope.Text(Names.Color), scope.Optional<ReportValue<bool>>(Names.Visible)),
				_ => throw new InvalidOperationException(),
			};
		}

		private static ReportDefinition.Parameter Parameter(Scope scope)
		{
			var name = scope.Text(Names.Name);
			var label = scope.Text(Names.Label);
			var type = (FieldType)scope.Number(Names.Type);
			bool required = scope.Number(Names.Required) != 0;
			bool nullable = scope.Number(Names.Nullable) != 0;

			return scope.Has(Names.DefaultValue) ?
				new ReportDefinition.Parameter(name, label, type, required, nullable, scope.Get(Names.DefaultValue).Reference) :
				new ReportDefinition.Parameter(name, label, type, required, nullable);
		}
		#endregion

		#region 节点检查
		private void Check(Scope scope)
		{
			if(scope.Names != null)
			{
				var member = scope.Node == DefinitionContract.Input ? Names.Alias : Names.Name;

				if(scope.Has(member))
				{
					var name = scope.Text(member);
					int id = scope.Get(member).Id;

					if(!scope.Names.TryAdd(name, id))
					{
						int first = scope.Names[name];
						this.Report(Factory.Duplicate(_map.Path(id), _map.Path(first)), _map.Locate(id), _map.Locate(first));
					}
				}
			}

			if(scope.Node == DefinitionContract.Parameter && scope.Has(Names.DefaultValue) && scope.Has(Names.Type))
				this.CheckDefault(scope);
			else if(scope.Node == DefinitionContract.Field && scope.Has(Names.Type))
				this.CheckPrecision(scope);
			else if(scope.Node == DefinitionContract.Page)
			{
				this.CheckMargin(scope, Names.Width, Names.MarginLeft, Names.MarginRight);
				this.CheckMargin(scope, Names.Height, Names.MarginTop, Names.MarginBottom);
			}
		}

		private void CheckDefault(Scope scope)
		{
			var type = (FieldType)scope.Number(Names.Type);
			ref var slot = ref scope.Get(Names.DefaultValue);
			int branch = slot.Id + 1;

			if(DefinitionContract.DefaultValue.Members[slot.Number].Name == Names.Literal &&
				!DefinitionScalar.TryParseLiteral(type, (string)slot.Reference!, out slot.Reference, out var error))
			{
				slot.State = State.Invalid;
				scope.Current = scope.Node.IndexOf(Names.DefaultValue);
				this.Report(Factory.FormatScalar(_map.Path(slot.Id), Kind.Literal, error), _map.Locate(branch));
				return;
			}

			if(!scope.Has(Names.Required) || !scope.Has(Names.Nullable))
				return;

			var issue = ReportDefinition.Parameter.CheckDefault(type, scope.Number(Names.Required) != 0, scope.Number(Names.Nullable) != 0, slot.Reference);

			if(issue != ReportDefinition.Parameter.DefaultError.None)
			{
				int related = scope.Get(issue == ReportDefinition.Parameter.DefaultError.Required ? Names.Required : Names.Nullable).Id;
				this.Report(Factory.ParameterDefault(_map.Path(slot.Id), _map.Path(related)), _map.Locate(branch), _map.Locate(related));
			}
		}

		private void CheckPrecision(Scope scope)
		{
			if(scope.Get(Names.Precision).State == State.Invalid || scope.Get(Names.Scale).State == State.Invalid)
				return;

			var error = ResultSchema.CheckPrecision((FieldType)scope.Number(Names.Type), (byte?)scope.Optional(Names.Precision), (byte?)scope.Optional(Names.Scale));

			if(error == ResultSchema.PrecisionError.None)
				return;

			var name = error switch
			{
				ResultSchema.PrecisionError.NotDecimal when !scope.Has(Names.Precision) => Names.Scale,
				ResultSchema.PrecisionError.MissingScale or ResultSchema.PrecisionError.ScaleExceedsPrecision => Names.Scale,
				_ => Names.Precision,
			};

			int related = scope.Get(error == ResultSchema.PrecisionError.ScaleExceedsPrecision ? Names.Precision : Names.Type).Id;
			var path = this.Path(scope.Id, scope.Node.Members[scope.Node.IndexOf(name)]);
			var point = scope.Has(name) ? _map.Locate(scope.Get(name).Id) : _map.Locate(scope.Id, nearby: true);
			this.Report(Factory.FieldPrecision(path, _map.Path(related), error), point, _map.Locate(related));
		}

		private void CheckMargin(Scope scope, string extent, string first, string second)
		{
			if(scope.Has(extent) && scope.Has(first) && scope.Has(second) &&
				!ReportDefinition.Section.PageSettings.Fits(scope.Number(extent), scope.Number(first), scope.Number(second)))
			{
				int id = scope.Get(second).Id;
				int related = scope.Get(extent).Id;
				this.Report(Factory.PageMargin(_map.Path(id), _map.Path(related)), _map.Locate(id), _map.Locate(related));
			}
		}
		#endregion

		#region 构建定义
		private ReportDefinition? Build(Scope scope)
		{
			var builder = ReportDefinition.CreateBuilder(scope.Text(Names.Name), scope.Text(Names.Title), scope.Text(Names.Culture), _version!);
			Copy(scope, Names.Sources, builder.Sources);
			Copy(scope, Names.Parameters, builder.Parameters);
			Copy(scope, Names.Datasets, builder.Datasets);
			Copy(scope, Names.Calculations, builder.Calculations);
			Copy(scope, Names.Resources, builder.Resources);
			Copy(scope, Names.Sections, builder.Sections);
			Copy(scope, Names.Extensions, builder.Extensions);
			builder.ReportHeader = scope.Optional<ReportDefinition.Band>(Names.ReportHeader);
			builder.ReportFooter = scope.Optional<ReportDefinition.Band>(Names.ReportFooter);

			int limit = DefinitionContract.MAXIMUM_DIAGNOSTICS - _issues.Count - 1;
			builder.TryBuildCore(limit, _cancellation, out var definition, out var diagnostics, out bool truncated);

			foreach(var diagnostic in diagnostics)
			{
				var primary = _map.TryGet(diagnostic.Path, out var location) ? location : _map.Locate(scope.Id, nearby: true);
				this.Report(diagnostic, primary, diagnostic.RelatedPath != null && _map.TryGet(diagnostic.RelatedPath, out var related) ? related : null);
			}

			if(truncated)
				this.Stop(Factory.FormatIncomplete());

			return definition;

			static void Copy<T>(Scope source, string name, IList<T> target)
			{
				if(source.Get(name).Reference is List<T> items)
				{
					foreach(var item in items)
						target.Add(item);
				}
			}
		}
		#endregion
	}
}
