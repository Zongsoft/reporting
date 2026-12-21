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

using Kind = Zongsoft.Reporting.Definitions.DefinitionScalar.Kind;

namespace Zongsoft.Reporting.Definitions;

/// <summary>描述当前版本的成员顺序、模型路径和两种文件表示。</summary>
internal static class DefinitionContract
{
	#region 文档限制
	public const int MAXIMUM_BYTES = 1024 * 1024;
	public const int MAXIMUM_DEPTH = 64;
	public const int MAXIMUM_ITEMS = 1024;
	public const int MAXIMUM_NODES = 50000;
	public const int MAXIMUM_DIAGNOSTICS = 100;
	#endregion

	#region 节点定义
	public static readonly Node Source;
	public static readonly Node DefaultValue;
	public static readonly Node Parameter;
	public static readonly Node TableOrView;
	public static readonly Node Script;
	public static readonly Node Command;
	public static readonly Node Request;
	public static readonly Node Argument;
	public static readonly Node Query;
	public static readonly Node Shared;
	public static readonly Node Supplied;
	public static readonly Node Binding;
	public static readonly Node Field;
	public static readonly Node Dataset;
	public static readonly Node RevisionReference;
	public static readonly Node Input;
	public static readonly Node Key;
	public static readonly Node Measure;
	public static readonly Node Calculation;
	public static readonly Node Resource;
	public static readonly Node Box;
	public static readonly Node Style;
	public static readonly Node Formula;
	public static readonly Node Value;
	public static readonly Node Visible;
	public static readonly Node Format;
	public static readonly Node TextBox;
	public static readonly Node Column;
	public static readonly Node Table;
	public static readonly Node Card;
	public static readonly Node Chart;
	public static readonly Node Image;
	public static readonly Node Line;
	public static readonly Node Component;
	public static readonly Node Band;
	public static readonly Node Page;
	public static readonly Node Section;
	public static readonly Node Extension;
	public static readonly Node Report;
	#endregion

	#region 构造函数
	static DefinitionContract()
	{
		Source = new(nameof(Source), false,
			Member.Attribute(Names.Name, nameof(DataSourceDefinition.Name), Kind.Identifier),
			Member.Attribute(Names.Driver, nameof(DataSourceDefinition.Driver), Kind.Identifier),
			Member.Attribute(Names.Ref, nameof(DataSourceDefinition.Reference), Kind.Reference));

		DefaultValue = new(nameof(DefaultValue), true,
			Member.Element(Names.Literal, string.Empty, Kind.Literal),
			Member.Element(Names.IsNull, string.Empty, Kind.True));

		Parameter = new(nameof(Parameter), false,
			Member.Attribute(Names.Name, nameof(ReportDefinition.Parameter.Name), Kind.Identifier),
			Member.Attribute(Names.Type, nameof(ReportDefinition.Parameter.Type), Kind.FieldType),
			Member.Attribute(Names.Required, nameof(ReportDefinition.Parameter.Required), Kind.Boolean),
			Member.Attribute(Names.Nullable, nameof(ReportDefinition.Parameter.Nullable), Kind.Boolean),
			Member.Element(Names.Label, nameof(ReportDefinition.Parameter.Label), Kind.Label),
			Member.Object(Names.DefaultValue, nameof(ReportDefinition.Parameter.DefaultValue), DefaultValue, optional: true));

		TableOrView = new(nameof(TableOrView), false,
			Member.Attribute(Names.Schema, nameof(QueryRequest.TableOrView.Schema), Kind.Identifier, optional: true),
			Member.Attribute(Names.Name, nameof(QueryRequest.TableOrView.Name), Kind.Identifier));

		Script = new(nameof(Script), false,
			Member.Attribute(Names.Language, nameof(QueryRequest.Script.Language), Kind.Identifier),
			Member.Text(Names.Text, nameof(QueryRequest.Script.Text), Kind.Text));

		Command = new(nameof(Command), false,
			Member.Attribute(Names.Name, nameof(QueryRequest.Command.Name), Kind.Reference),
			Member.Attribute(Names.ResultIndex, nameof(QueryRequest.Command.ResultIndex), Kind.ResultIndex));

		Request = new(nameof(Request), true,
			Member.Object(Names.TableOrView, string.Empty, TableOrView),
			Member.Object(Names.Script, string.Empty, Script),
			Member.Object(Names.Command, string.Empty, Command));

		Argument = new(nameof(Argument), false,
			Member.Attribute(Names.Name, nameof(QueryArgument.Name), Kind.Identifier),
			Member.Attribute(Names.ParameterName, nameof(QueryArgument.ParameterName), Kind.Identifier));

		Query = new(nameof(Query), false,
			Member.Attribute(Names.SourceName, nameof(DatasetBinding.Query.SourceName), Kind.Identifier),
			Member.Object(Names.Request, nameof(DatasetBinding.Query.Request), Request),
			Member.Collection(Names.Arguments, nameof(DatasetBinding.Query.Arguments), Argument, Names.Argument, optional: true));

		Shared = new(nameof(Shared), false,
			Member.Attribute(Names.Ref, nameof(DatasetBinding.Shared.Reference), Kind.Reference),
			Member.Attribute(Names.Revision, nameof(DatasetBinding.Shared.Revision), Kind.Revision),
			Member.Collection(Names.Arguments, nameof(DatasetBinding.Shared.Arguments), Argument, Names.Argument, optional: true));

		Supplied = new(nameof(Supplied), false,
			Member.Attribute(Names.Slot, nameof(DatasetBinding.Supplied.Slot), Kind.Identifier));

		Binding = new(nameof(Binding), true,
			Member.Object(Names.Query, string.Empty, Query),
			Member.Object(Names.Shared, string.Empty, Shared),
			Member.Object(Names.Supplied, string.Empty, Supplied));

		Field = new(nameof(Field), false,
			Member.Attribute(Names.Name, nameof(ResultField.Name), Kind.Identifier),
			Member.Attribute(Names.Type, nameof(ResultField.Type), Kind.FieldType),
			Member.Attribute(Names.Nullable, nameof(ResultField.Nullable), Kind.Boolean),
			Member.Attribute(Names.Role, nameof(ResultField.Role), Kind.FieldRole),
			Member.Attribute(Names.Precision, nameof(ResultField.Precision), Kind.Precision, optional: true),
			Member.Attribute(Names.Scale, nameof(ResultField.Scale), Kind.Scale, optional: true),
			Member.Element(Names.Label, nameof(ResultField.Label), Kind.Label));

		Dataset = new(nameof(Dataset), false,
			Member.Attribute(Names.Name, nameof(DatasetDefinition.Name), Kind.Identifier),
			Member.Object(Names.Binding, nameof(DatasetDefinition.Binding), Binding),
			Member.Collection(Names.Fields, nameof(DatasetDefinition.Schema) + "." + nameof(ResultSchema.Fields), Field, Names.Field));

		RevisionReference = new(nameof(RevisionReference), false,
			Member.Attribute(Names.Ref, nameof(Definitions.RevisionReference.Reference), Kind.Reference),
			Member.Attribute(Names.Revision, nameof(Definitions.RevisionReference.Revision), Kind.Revision));

		Input = new(nameof(Input), false,
			Member.Attribute(Names.Alias, nameof(ReportDefinition.Calculation.Input.Alias), Kind.Identifier),
			Member.Attribute(Names.ResultName, nameof(ReportDefinition.Calculation.Input.ResultName), Kind.Identifier));

		Key = new(nameof(Key), false,
			Member.Attribute(Names.Field, nameof(ReportDefinition.Calculation.Key.Field), Kind.Identifier));

		Measure = new(nameof(Measure), false,
			Member.Attribute(Names.Field, nameof(ReportDefinition.Calculation.Measure.Field), Kind.Identifier),
			Member.Attribute(Names.Aggregate, nameof(ReportDefinition.Calculation.Measure.Aggregate), Kind.CalculationAggregate));

		Calculation = new(nameof(Calculation), false,
			Member.Attribute(Names.Name, nameof(ReportDefinition.Calculation.Name), Kind.Identifier),
			Member.Object(Names.Function, nameof(ReportDefinition.Calculation.Function), RevisionReference),
			Member.Collection(Names.Inputs, nameof(ReportDefinition.Calculation.Inputs), Input, Names.Input),
			Member.Collection(Names.Keys, nameof(ReportDefinition.Calculation.Keys), Key, Names.Key),
			Member.Collection(Names.Measures, nameof(ReportDefinition.Calculation.Measures), Measure, Names.Measure),
			Member.Collection(Names.Fields, nameof(ReportDefinition.Calculation.Schema) + "." + nameof(ResultSchema.Fields), Field, Names.Field));

		Resource = new(nameof(Resource), false,
			Member.Attribute(Names.Name, nameof(ReportDefinition.Resource.Name), Kind.Identifier),
			Member.Attribute(Names.MediaType, nameof(ReportDefinition.Resource.MediaType), Kind.MediaType),
			Member.Object(Names.Asset, nameof(ReportDefinition.Resource.Asset), RevisionReference));

		Box = new(nameof(Box), false,
			Member.Attribute(Names.X, nameof(ComponentDefinition.Bounds.X), Kind.Offset),
			Member.Attribute(Names.Y, nameof(ComponentDefinition.Bounds.Y), Kind.Offset),
			Member.Attribute(Names.Width, nameof(ComponentDefinition.Bounds.Width), Kind.Size),
			Member.Attribute(Names.Height, nameof(ComponentDefinition.Bounds.Height), Kind.Size));

		Formula = new(nameof(Formula), false,
			Member.Attribute(Names.Language, nameof(ReportValue<string>.Formula.Language), Kind.Identifier),
			Member.Text(Names.Text, nameof(ReportValue<string>.Formula.Text), Kind.Text));

		Value = new(nameof(Value), true,
			Member.Element(Names.Literal, string.Empty, Kind.Literal),
			Member.Object(Names.Formula, string.Empty, Formula));

		Visible = new(nameof(Visible), true,
			Member.Element(Names.Literal, string.Empty, Kind.Boolean),
			Member.Object(Names.Formula, string.Empty, Formula));

		Format = new(nameof(Format), true,
			Member.Element(Names.Literal, string.Empty, Kind.Label),
			Member.Object(Names.Formula, string.Empty, Formula));

		Style = new(nameof(Style), false,
			Member.Attribute(Names.FontSize, nameof(ComponentDefinition.StyleSettings.FontSize), Kind.Size, optional: true),
			Member.Attribute(Names.Color, nameof(ComponentDefinition.StyleSettings.Color), Kind.Color, optional: true),
			Member.Attribute(Names.Background, nameof(ComponentDefinition.StyleSettings.Background), Kind.Color, optional: true),
			Member.Attribute(Names.Align, nameof(ComponentDefinition.StyleSettings.Alignment), Kind.Alignment, optional: true),
			Member.Element(Names.Font, nameof(ComponentDefinition.StyleSettings.Font), Kind.Label, optional: true),
			Member.Object(Names.Format, nameof(ComponentDefinition.StyleSettings.Format), Format, optional: true));

		TextBox = new(nameof(TextBox), false,
			Member.Attribute(Names.Name, nameof(ComponentDefinition.TextBox.Name), Kind.Identifier),
			Member.Object(Names.Box, nameof(ComponentDefinition.TextBox.Box), Box),
			Member.Object(Names.Visible, nameof(ComponentDefinition.TextBox.Visible), Visible, optional: true),
			Member.Object(Names.Style, nameof(ComponentDefinition.TextBox.Style), Style, optional: true),
			Member.Object(Names.Value, nameof(ComponentDefinition.TextBox.Value), Value));

		Column = new(nameof(Column), false,
			Member.Attribute(Names.Field, nameof(ComponentDefinition.Table.Column.Field), Kind.Identifier),
			Member.Attribute(Names.Width, nameof(ComponentDefinition.Table.Column.Width), Kind.Size),
			Member.Attribute(Names.Total, nameof(ComponentDefinition.Table.Column.Total), Kind.Aggregate, optional: true),
			Member.Element(Names.Label, nameof(ComponentDefinition.Table.Column.Label), Kind.Label),
			Member.Object(Names.Style, nameof(ComponentDefinition.Table.Column.Style), Style, optional: true));

		Table = new(nameof(Table), false,
			Member.Attribute(Names.Name, nameof(ComponentDefinition.Table.Name), Kind.Identifier),
			Member.Attribute(Names.ResultName, nameof(ComponentDefinition.Table.ResultName), Kind.Identifier),
			Member.Attribute(Names.RepeatHeader, nameof(ComponentDefinition.Table.RepeatHeader), Kind.Boolean),
			Member.Attribute(Names.GroupBy, nameof(ComponentDefinition.Table.GroupBy), Kind.Identifier, optional: true),
			Member.Object(Names.Box, nameof(ComponentDefinition.Table.Box), Box),
			Member.Object(Names.Visible, nameof(ComponentDefinition.Table.Visible), Visible, optional: true),
			Member.Object(Names.Style, nameof(ComponentDefinition.Table.Style), Style, optional: true),
			Member.Collection(Names.Columns, nameof(ComponentDefinition.Table.Columns), Column, Names.Column));

		Card = new(nameof(Card), false,
			Member.Attribute(Names.Name, nameof(ComponentDefinition.Card.Name), Kind.Identifier),
			Member.Attribute(Names.ResultName, nameof(ComponentDefinition.Card.ResultName), Kind.Identifier),
			Member.Attribute(Names.Field, nameof(ComponentDefinition.Card.Field), Kind.Identifier),
			Member.Attribute(Names.Aggregate, nameof(ComponentDefinition.Card.Aggregate), Kind.Aggregate),
			Member.Object(Names.Box, nameof(ComponentDefinition.Card.Box), Box),
			Member.Object(Names.Visible, nameof(ComponentDefinition.Card.Visible), Visible, optional: true),
			Member.Object(Names.Style, nameof(ComponentDefinition.Card.Style), Style, optional: true),
			Member.Element(Names.Label, nameof(ComponentDefinition.Card.Label), Kind.Label));

		Chart = new(nameof(Chart), false,
			Member.Attribute(Names.Name, nameof(ComponentDefinition.Chart.Name), Kind.Identifier),
			Member.Attribute(Names.ResultName, nameof(ComponentDefinition.Chart.ResultName), Kind.Identifier),
			Member.Attribute(Names.Kind, nameof(ComponentDefinition.Chart.Kind), Kind.ChartKind),
			Member.Attribute(Names.Category, nameof(ComponentDefinition.Chart.Category), Kind.Identifier),
			Member.Attribute(Names.Measure, nameof(ComponentDefinition.Chart.Measure), Kind.Identifier),
			Member.Attribute(Names.Aggregate, nameof(ComponentDefinition.Chart.Aggregate), Kind.Aggregate),
			Member.Object(Names.Box, nameof(ComponentDefinition.Chart.Box), Box),
			Member.Object(Names.Visible, nameof(ComponentDefinition.Chart.Visible), Visible, optional: true),
			Member.Object(Names.Style, nameof(ComponentDefinition.Chart.Style), Style, optional: true));

		Image = new(nameof(Image), false,
			Member.Attribute(Names.Name, nameof(ComponentDefinition.Image.Name), Kind.Identifier),
			Member.Attribute(Names.ResourceName, nameof(ComponentDefinition.Image.ResourceName), Kind.Identifier),
			Member.Object(Names.Box, nameof(ComponentDefinition.Image.Box), Box),
			Member.Object(Names.Visible, nameof(ComponentDefinition.Image.Visible), Visible, optional: true),
			Member.Element(Names.Alt, nameof(ComponentDefinition.Image.AlternativeText), Kind.Label));

		Line = new(nameof(Line), false,
			Member.Attribute(Names.Name, nameof(ComponentDefinition.Line.Name), Kind.Identifier),
			Member.Attribute(Names.Color, nameof(ComponentDefinition.Line.Color), Kind.Color),
			Member.Object(Names.Box, nameof(ComponentDefinition.Line.Box), Box),
			Member.Object(Names.Visible, nameof(ComponentDefinition.Line.Visible), Visible, optional: true));

		Component = new(nameof(Component), true,
			Member.Object(Names.TextBox, string.Empty, TextBox),
			Member.Object(Names.Table, string.Empty, Table),
			Member.Object(Names.Card, string.Empty, Card),
			Member.Object(Names.Chart, string.Empty, Chart),
			Member.Object(Names.Image, string.Empty, Image),
			Member.Object(Names.Line, string.Empty, Line));

		Band = new(nameof(Band), false,
			Member.Attribute(Names.Height, nameof(ReportDefinition.Band.Height), Kind.Size),
			Member.Collection(Names.Items, nameof(ReportDefinition.Band.Items), Component, null));

		Page = new(nameof(Page), false,
			Member.Attribute(Names.Width, nameof(ReportDefinition.Section.PageSettings.Width), Kind.Size),
			Member.Attribute(Names.Height, nameof(ReportDefinition.Section.PageSettings.Height), Kind.Size),
			Member.Attribute(Names.MarginTop, nameof(ReportDefinition.Section.PageSettings.MarginTop), Kind.Offset),
			Member.Attribute(Names.MarginRight, nameof(ReportDefinition.Section.PageSettings.MarginRight), Kind.Offset),
			Member.Attribute(Names.MarginBottom, nameof(ReportDefinition.Section.PageSettings.MarginBottom), Kind.Offset),
			Member.Attribute(Names.MarginLeft, nameof(ReportDefinition.Section.PageSettings.MarginLeft), Kind.Offset));

		Section = new(nameof(Section), false,
			Member.Attribute(Names.Name, nameof(ReportDefinition.Section.Name), Kind.Identifier),
			Member.Object(Names.Page, nameof(ReportDefinition.Section.Page), Page),
			Member.Object(Names.PageHeader, nameof(ReportDefinition.Section.PageHeader), Band, optional: true),
			Member.Object(Names.Body, nameof(ReportDefinition.Section.Body), Band),
			Member.Object(Names.PageFooter, nameof(ReportDefinition.Section.PageFooter), Band, optional: true));

		Extension = new(nameof(Extension), false,
			Member.Attribute(Names.Namespace, nameof(ReportDefinition.Extension.Namespace), Kind.Reference),
			Member.Attribute(Names.Name, nameof(ReportDefinition.Extension.Name), Kind.Identifier),
			Member.Attribute(Names.Revision, nameof(ReportDefinition.Extension.Revision), Kind.Revision),
			Member.Attribute(Names.Required, nameof(ReportDefinition.Extension.Required), Kind.Boolean),
			Member.Text(Names.Value, nameof(ReportDefinition.Extension.Value), Kind.Literal));

		Report = new(nameof(Report), false,
			Member.Attribute(Names.Version, nameof(ReportDefinition.Version), Kind.Version),
			Member.Attribute(Names.Name, nameof(ReportDefinition.Name), Kind.Identifier),
			Member.Attribute(Names.Culture, nameof(ReportDefinition.Culture), Kind.Culture),
			Member.Element(Names.Title, nameof(ReportDefinition.Title), Kind.Label),
			Member.Collection(Names.Sources, nameof(ReportDefinition.Sources), Source, Names.Source, optional: true),
			Member.Collection(Names.Parameters, nameof(ReportDefinition.Parameters), Parameter, Names.Parameter, optional: true),
			Member.Collection(Names.Datasets, nameof(ReportDefinition.Datasets), Dataset, Names.Dataset, optional: true),
			Member.Collection(Names.Calculations, nameof(ReportDefinition.Calculations), Calculation, Names.Calculation, optional: true),
			Member.Collection(Names.Resources, nameof(ReportDefinition.Resources), Resource, Names.Resource, optional: true),
			Member.Object(Names.ReportHeader, nameof(ReportDefinition.ReportHeader), Band, optional: true),
			Member.Collection(Names.Sections, nameof(ReportDefinition.Sections), Section, Names.Section),
			Member.Object(Names.ReportFooter, nameof(ReportDefinition.ReportFooter), Band, optional: true),
			Member.Collection(Names.Extensions, nameof(ReportDefinition.Extensions), Extension, Names.Extension, optional: true));
	}
	#endregion

	#region 成员名称
	public static class Names
	{
		public const string Aggregate = "aggregate";
		public const string Alias = "alias";
		public const string Align = "align";
		public const string Alt = "alt";
		public const string Argument = "argument";
		public const string Arguments = "arguments";
		public const string Asset = "asset";
		public const string Background = "background";
		public const string Binding = "binding";
		public const string Body = "body";
		public const string Box = "box";
		public const string Calculation = "calculation";
		public const string Calculations = "calculations";
		public const string Card = "card";
		public const string Category = "category";
		public const string Chart = "chart";
		public const string Color = "color";
		public const string Column = "column";
		public const string Columns = "columns";
		public const string Command = "command";
		public const string Culture = "culture";
		public const string Dataset = "dataset";
		public const string Datasets = "datasets";
		public const string DefaultValue = "defaultValue";
		public const string Driver = "driver";
		public const string Extension = "extension";
		public const string Extensions = "extensions";
		public const string Field = "field";
		public const string Fields = "fields";
		public const string Font = "font";
		public const string FontSize = "fontSize";
		public const string Format = "format";
		public const string Formula = "formula";
		public const string Function = "function";
		public const string GroupBy = "groupBy";
		public const string Height = "height";
		public const string Image = "image";
		public const string Input = "input";
		public const string Inputs = "inputs";
		public const string IsNull = "isNull";
		public const string Items = "items";
		public const string Key = "key";
		public const string Keys = "keys";
		public const string Kind = "kind";
		public const string Label = "label";
		public const string Language = "language";
		public const string Line = "line";
		public const string Literal = "literal";
		public const string MarginBottom = "marginBottom";
		public const string MarginLeft = "marginLeft";
		public const string MarginRight = "marginRight";
		public const string MarginTop = "marginTop";
		public const string Measure = "measure";
		public const string Measures = "measures";
		public const string MediaType = "mediaType";
		public const string Name = "name";
		public const string Namespace = "namespace";
		public const string Nullable = "nullable";
		public const string Page = "page";
		public const string PageFooter = "pageFooter";
		public const string PageHeader = "pageHeader";
		public const string Parameter = "parameter";
		public const string ParameterName = "parameterName";
		public const string Parameters = "parameters";
		public const string Precision = "precision";
		public const string Query = "query";
		public const string Ref = "ref";
		public const string RepeatHeader = "repeatHeader";
		public const string Report = "report";
		public const string ReportFooter = "reportFooter";
		public const string ReportHeader = "reportHeader";
		public const string Request = "request";
		public const string Required = "required";
		public const string Resource = "resource";
		public const string ResourceName = "resourceName";
		public const string Resources = "resources";
		public const string ResultIndex = "resultIndex";
		public const string ResultName = "resultName";
		public const string Revision = "revision";
		public const string Role = "role";
		public const string Scale = "scale";
		public const string Schema = "schema";
		public const string Script = "script";
		public const string Section = "section";
		public const string Sections = "sections";
		public const string Shared = "shared";
		public const string Slot = "slot";
		public const string Source = "source";
		public const string SourceName = "sourceName";
		public const string Sources = "sources";
		public const string Style = "style";
		public const string Supplied = "supplied";
		public const string Table = "table";
		public const string TableOrView = "tableOrView";
		public const string Text = "text";
		public const string TextBox = "textBox";
		public const string Title = "title";
		public const string Total = "total";
		public const string Type = "type";
		public const string Value = "value";
		public const string Version = "version";
		public const string Visible = "visible";
		public const string Width = "width";
		public const string X = "x";
		public const string Y = "y";
	}
	#endregion

	#region 嵌套类型
	public enum Form { Attribute, Element, Text, Object, Collection }

	public sealed class Node
	{
		public Node(string name, bool choice, params ReadOnlySpan<Member> members)
		{
			this.Name = name;
			this.IsChoice = choice;
			this.Members = [.. members];

			if(members.Length < (choice ? 2 : 1))
				throw new InvalidOperationException();

			bool content = false;
			bool text = false;

			for(int i = 0; i < members.Length; i++)
			{
				var member = members[i];

				if(this.IndexOf(member.Name) != i || (choice && (member.Optional || member.Form is not (Form.Element or Form.Object))))
					throw new InvalidOperationException();

				if(text || (content && member.Form is Form.Attribute or Form.Text))
					throw new InvalidOperationException();

				content |= member.Form != Form.Attribute;
				text = member.Form == Form.Text;
			}
		}

		public string Name { get; }
		public bool IsChoice { get; }
		public ImmutableArray<Member> Members { get; }

		public int IndexOf(string name)
		{
			for(int i = 0; i < this.Members.Length; i++)
			{
				if(this.Members[i].Name == name)
					return i;
			}

			return -1;
		}

		public override string ToString() => this.Name;
	}

	public sealed class Member
	{
		private Member(string name, string path, Form form, bool optional, Kind? scalar, Node? target = null, string? itemName = null)
		{
			this.Name = name;
			this.Path = path;
			this.Form = form;
			this.Optional = optional;
			this.Scalar = scalar;
			this.Target = target;
			this.ItemName = itemName;
		}

		public string Name { get; }
		public string Path { get; }
		public Form Form { get; }
		public bool Optional { get; }
		public Kind? Scalar { get; }
		public Node? Target { get; }
		public string? ItemName { get; }

		public static Member Attribute(string name, string path, Kind kind, bool optional = false) => new(name, path, Form.Attribute, optional, kind);
		public static Member Element(string name, string path, Kind kind, bool optional = false) => new(name, path, Form.Element, optional, kind);
		public static Member Text(string name, string path, Kind kind) => new(name, path, Form.Text, false, kind);
		public static Member Object(string name, string path, Node target, bool optional = false) =>
			new(name, path, Form.Object, optional, null, target ?? throw new ArgumentNullException(nameof(target)));

		public static Member Collection(string name, string path, Node target, string? itemName, bool optional = false)
		{
			if(target.IsChoice != (itemName == null) || (target.IsChoice && target.Members.Any(member => member.Form != Form.Object)))
				throw new InvalidOperationException();

			return new(name, path, Form.Collection, optional, null, target, itemName);
		}

		public override string ToString() => $"{this.Form} {this.Name}";
	}
	#endregion
}
