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

using System.Text;
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Data;

using Form = Zongsoft.Reporting.Definitions.DefinitionContract.Form;
using Node = Zongsoft.Reporting.Definitions.DefinitionContract.Node;
using Kind = Zongsoft.Reporting.Definitions.DefinitionScalar.Kind;
using Names = Zongsoft.Reporting.Definitions.DefinitionContract.Names;
using Member = Zongsoft.Reporting.Definitions.DefinitionContract.Member;
using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionWriter
{
	private sealed class Context(Emitter emitter, CancellationToken cancellation)
	{
		#region 私有变量
		private Frame[] _frames = new Frame[16];
		private int _depth;
		private int _nodes;
		#endregion

		#region 公共属性
		public ReportDiagnostic? Error { get; private set; }
		#endregion

		#region 写出方法
		[MemberNotNullWhen(false, nameof(Error))]
		public bool WriteReport(ReportDefinition definition)
		{
			if(this.Begin(null) && this.WriteMembers(definition) && this.End())
				return true;

			this.Error ??= Factory.FormatLimit(DefinitionContract.MAXIMUM_BYTES);
			return false;
		}

		private bool WriteObject(string name, object item) =>
			this.Begin(this.Take(name, Form.Object)) && this.WriteMembers(item) && this.End();

		private bool WritePlacement(ComponentDefinition item) =>
			this.Begin(this.Take(Names.Box, Form.Object)) &&
			this.WriteNumber(Names.X, item.Box.X) && this.WriteNumber(Names.Y, item.Box.Y) &&
			this.WriteNumber(Names.Width, item.Box.Width) && this.WriteNumber(Names.Height, item.Box.Height) &&
			this.End() && (item.Visible is ReportValue<bool>.Literal { Value: true } || this.WriteObject(Names.Visible, item.Visible));

		private bool WriteItems<T>(string name, ReadOnlySpan<T> items) where T : class
		{
			var member = this.Take(name, Form.Collection);

			if(items.Length == 0)
				return member.Optional || this.Fail(Factory.FormatEmptyCollection(this.Path(member), name));

			if(items.Length > DefinitionContract.MAXIMUM_ITEMS)
				return this.Fail(Factory.FormatCollectionLimit(this.Path(member), DefinitionContract.MAXIMUM_ITEMS));

			if(!this.Count(member))
				return false;

			emitter.BeginArray(member);

			for(int i = 0; i < items.Length; i++)
			{
				if(!this.Begin(member, i) || !this.WriteMembers(items[i]) || !this.End())
					return false;
			}

			emitter.EndArray();
			return !emitter.Overflow;
		}

		private bool WriteDefault(string name, ReportDefinition.Parameter parameter)
		{
			if(!this.Begin(this.Take(name, Form.Object)))
				return false;

			if(parameter.DefaultValue == null)
				return this.WriteFlag(Names.IsNull, true) && this.End();

			if(!DefinitionScalar.TryFormatLiteral(parameter.Type, parameter.DefaultValue, out var text, out var error))
				return this.Fail(Factory.FormatScalar(this.Path(), Kind.Literal, error));

			return this.WriteText(Names.Literal, new(text)) && this.End();
		}
		#endregion

		#region 节点进度
		private bool Begin(Member? member, int index = -1)
		{
			cancellation.ThrowIfCancellationRequested();

			if(!this.Count(member))
				return false;

			if(_depth == _frames.Length)
				Array.Resize(ref _frames, _depth * 2);

			_frames[_depth++] = new Frame(member, index);
			emitter.Begin(member, index >= 0);
			return !emitter.Overflow;
		}

		private bool End()
		{
			ref var frame = ref _frames[--_depth];

			if(frame.Node.IsChoice)
			{
				if(frame.Next == 0)
					throw new InvalidOperationException();
			}
			else
			{
				for(int i = frame.Next; i < frame.Node.Members.Length; i++)
				{
					if(!frame.Node.Members[i].Optional)
						throw new InvalidOperationException();
				}
			}

			emitter.End(frame.Member, frame.Index >= 0);
			return !emitter.Overflow;
		}

		private Member Take(string name, Form? form = null)
		{
			ref var frame = ref _frames[_depth - 1];
			var node = frame.Node;

			if(node.IsChoice && frame.Next != 0)
				throw new InvalidOperationException();

			while(frame.Next < node.Members.Length)
			{
				var member = node.Members[frame.Next++];

				if(member.Name == name && (form.HasValue ? member.Form == form : member.Scalar.HasValue))
					return member;

				if(!node.IsChoice && !member.Optional)
					break;
			}

			throw new InvalidOperationException();
		}

		private bool Count(Member? member) => ++_nodes <= DefinitionContract.MAXIMUM_NODES ||
			this.Fail(Factory.FormatNodeLimit(this.Path(member), DefinitionContract.MAXIMUM_NODES));

		private bool Fail(ReportDiagnostic error)
		{
			this.Error = error;
			return false;
		}

		private string Path(Member? member = null)
		{
			var path = new StringBuilder();

			for(int i = 1; i < _depth; i++)
			{
				ref var frame = ref _frames[i];
				Append(frame.Member!);

				if(frame.Index >= 0)
					path.Append('[').Append(frame.Index).Append(']');
			}

			if(member != null)
				Append(member);

			return path.ToString();

			void Append(Member current)
			{
				if(current.Path.Length == 0)
					return;

				if(path.Length > 0)
					path.Append('.');

				path.Append(current.Path);
			}
		}
		#endregion

		#region 标量写出
		private bool WriteNumber(string name, int number)
		{
			var member = this.Take(name);

			if(!DefinitionScalar.IsValid(member.Scalar!.Value, number))
				return this.Fail(Factory.FormatRange(this.Path(member)));

			emitter.Write(member, number);
			return !emitter.Overflow;
		}

		private bool WriteFlag(string name, bool flag)
		{
			var member = this.Take(name);

			if(!DefinitionScalar.IsValid(member.Scalar!.Value, flag ? 1 : 0))
				throw new InvalidOperationException();

			emitter.Write(member, flag);
			return !emitter.Overflow;
		}

		private bool WriteText(string name, DefinitionScalar.Value value)
		{
			var member = this.Take(name);
			var kind = member.Scalar!.Value;

			if(!DefinitionScalar.TryFormat(kind, value, out var text, out var error))
				return this.Fail(Factory.FormatScalar(this.Path(member), kind, error));

			emitter.Write(member, text, cancellation);
			return !emitter.Overflow;
		}
		#endregion

		#region 模型遍历
		private bool WriteMembers(object model)
		{
			var node = _frames[_depth - 1].Node;

			if(node == DefinitionContract.Binding)
			{
				return model switch
				{
					DatasetBinding.Query item => this.WriteObject(Names.Query, item),
					DatasetBinding.Shared item => this.WriteObject(Names.Shared, item),
					DatasetBinding.Supplied item => this.WriteObject(Names.Supplied, item),
					_ => throw new InvalidOperationException(),
				};
			}

			if(node == DefinitionContract.Request)
			{
				return model switch
				{
					QueryRequest.TableOrView item => this.WriteObject(Names.TableOrView, item),
					QueryRequest.Script item => this.WriteObject(Names.Script, item),
					QueryRequest.Command item => this.WriteObject(Names.Command, item),
					_ => throw new InvalidOperationException(),
				};
			}

			if(node == DefinitionContract.Value || node == DefinitionContract.Format || node == DefinitionContract.Visible)
			{
				return model switch
				{
					ReportValue<string>.Literal literal => this.WriteText(Names.Literal, new(literal.Value)),
					ReportValue<string>.Formula item => this.WriteObject(Names.Formula, item),
					ReportValue<bool>.Literal literal => this.WriteFlag(Names.Literal, literal.Value),
					ReportValue<bool>.Formula item => this.WriteObject(Names.Formula, item),
					_ => throw new InvalidOperationException(),
				};
			}

			if(node == DefinitionContract.Component)
			{
				return model switch
				{
					ComponentDefinition.TextBox item => this.WriteObject(Names.TextBox, item),
					ComponentDefinition.Table item => this.WriteObject(Names.Table, item),
					ComponentDefinition.Card item => this.WriteObject(Names.Card, item),
					ComponentDefinition.Chart item => this.WriteObject(Names.Chart, item),
					ComponentDefinition.Image item => this.WriteObject(Names.Image, item),
					ComponentDefinition.Line item => this.WriteObject(Names.Line, item),
					_ => throw new InvalidOperationException(),
				};
			}

			switch(model)
			{
				case DataSourceDefinition item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.Driver, new(item.Driver)) &&
						this.WriteText(Names.Ref, new(item.Reference));

				case ReportDefinition.Parameter item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.Type, new((int)item.Type)) &&
						this.WriteFlag(Names.Required, item.Required) &&
						this.WriteFlag(Names.Nullable, item.Nullable) &&
						this.WriteText(Names.Label, new(item.Label)) &&
						(!item.HasDefaultValue || this.WriteDefault(Names.DefaultValue, item));

				case QueryRequest.TableOrView item:
					return (item.Schema == null || this.WriteText(Names.Schema, new(item.Schema))) &&
						this.WriteText(Names.Name, new(item.Name));

				case QueryRequest.Script item:
					return this.WriteText(Names.Language, new(item.Language)) &&
						this.WriteText(Names.Text, new(item.Text));

				case QueryRequest.Command item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteNumber(Names.ResultIndex, item.ResultIndex);

				case QueryArgument item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.ParameterName, new(item.ParameterName));

				case DatasetBinding.Query item:
					return this.WriteText(Names.SourceName, new(item.SourceName)) &&
						this.WriteObject(Names.Request, item.Request) &&
						this.WriteItems(Names.Arguments, item.Arguments.AsSpan());

				case DatasetBinding.Shared item:
					return this.WriteText(Names.Ref, new(item.Reference)) &&
						this.WriteNumber(Names.Revision, item.Revision) &&
						this.WriteItems(Names.Arguments, item.Arguments.AsSpan());

				case DatasetBinding.Supplied item:
					return this.WriteText(Names.Slot, new(item.Slot));

				case ResultField item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.Type, new((int)item.Type)) &&
						this.WriteFlag(Names.Nullable, item.Nullable) &&
						this.WriteText(Names.Role, new((int)item.Role)) &&
						(item.Precision == null || this.WriteNumber(Names.Precision, item.Precision.Value)) &&
						(item.Scale == null || this.WriteNumber(Names.Scale, item.Scale.Value)) &&
						this.WriteText(Names.Label, new(item.Label));

				case DatasetDefinition item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteObject(Names.Binding, item.Binding) &&
						this.WriteItems(Names.Fields, item.Schema.Fields.AsSpan());

				case RevisionReference item:
					return this.WriteText(Names.Ref, new(item.Reference)) &&
						this.WriteNumber(Names.Revision, item.Revision);

				case ReportDefinition.Calculation.Input item:
					return this.WriteText(Names.Alias, new(item.Alias)) &&
						this.WriteText(Names.ResultName, new(item.ResultName));

				case ReportDefinition.Calculation.Key item:
					return this.WriteText(Names.Field, new(item.Field));

				case ReportDefinition.Calculation.Measure item:
					return this.WriteText(Names.Field, new(item.Field)) &&
						this.WriteText(Names.Aggregate, new((int)item.Aggregate));

				case ReportDefinition.Calculation item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteObject(Names.Function, item.Function) &&
						this.WriteItems(Names.Inputs, item.Inputs.AsSpan()) &&
						this.WriteItems(Names.Keys, item.Keys.AsSpan()) &&
						this.WriteItems(Names.Measures, item.Measures.AsSpan()) &&
						this.WriteItems(Names.Fields, item.Schema.Fields.AsSpan());

				case ReportDefinition.Resource item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.MediaType, new(item.MediaType)) &&
						this.WriteObject(Names.Asset, item.Asset);

				case ComponentDefinition.StyleSettings item:
					return (item.FontSize == null || this.WriteNumber(Names.FontSize, item.FontSize.Value)) &&
						(item.Color == null || this.WriteText(Names.Color, new(item.Color))) &&
						(item.Background == null || this.WriteText(Names.Background, new(item.Background))) &&
						(item.Alignment == null || this.WriteText(Names.Align, new((int)item.Alignment.Value))) &&
						(item.Font == null || this.WriteText(Names.Font, new(item.Font))) &&
						(item.Format == null || this.WriteObject(Names.Format, item.Format));

				case ReportValue<string>.Formula item:
					return this.WriteText(Names.Language, new(item.Language)) &&
						this.WriteText(Names.Text, new(item.Text));

				case ReportValue<bool>.Formula item:
					return this.WriteText(Names.Language, new(item.Language)) &&
						this.WriteText(Names.Text, new(item.Text));

				case ComponentDefinition.TextBox item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WritePlacement(item) &&
						(item.Style == null || this.WriteObject(Names.Style, item.Style)) &&
						this.WriteObject(Names.Value, item.Value);

				case ComponentDefinition.Table.Column item:
					return this.WriteText(Names.Field, new(item.Field)) &&
						this.WriteNumber(Names.Width, item.Width) &&
						(item.Total == null || this.WriteText(Names.Total, new((int)item.Total.Value))) &&
						this.WriteText(Names.Label, new(item.Label)) &&
						(item.Style == null || this.WriteObject(Names.Style, item.Style));

				case ComponentDefinition.Table item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.ResultName, new(item.ResultName)) &&
						this.WriteFlag(Names.RepeatHeader, item.RepeatHeader) &&
						(item.GroupBy == null || this.WriteText(Names.GroupBy, new(item.GroupBy))) &&
						this.WritePlacement(item) &&
						(item.Style == null || this.WriteObject(Names.Style, item.Style)) &&
						this.WriteItems(Names.Columns, item.Columns.AsSpan());

				case ComponentDefinition.Card item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.ResultName, new(item.ResultName)) &&
						this.WriteText(Names.Field, new(item.Field)) &&
						this.WriteText(Names.Aggregate, new((int)item.Aggregate)) &&
						this.WritePlacement(item) &&
						(item.Style == null || this.WriteObject(Names.Style, item.Style)) &&
						this.WriteText(Names.Label, new(item.Label));

				case ComponentDefinition.Chart item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.ResultName, new(item.ResultName)) &&
						this.WriteText(Names.Kind, new((int)item.Kind)) &&
						this.WriteText(Names.Category, new(item.Category)) &&
						this.WriteText(Names.Measure, new(item.Measure)) &&
						this.WriteText(Names.Aggregate, new((int)item.Aggregate)) &&
						this.WritePlacement(item) &&
						(item.Style == null || this.WriteObject(Names.Style, item.Style));

				case ComponentDefinition.Image item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.ResourceName, new(item.ResourceName)) &&
						this.WritePlacement(item) &&
						this.WriteText(Names.Alt, new(item.AlternativeText));

				case ComponentDefinition.Line item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.Color, new(item.Color)) &&
						this.WritePlacement(item);

				case ReportDefinition.Band item:
					return this.WriteNumber(Names.Height, item.Height) &&
						this.WriteItems(Names.Items, item.Items.AsSpan());

				case ReportDefinition.Section.PageSettings item:
					return this.WriteNumber(Names.Width, item.Width) &&
						this.WriteNumber(Names.Height, item.Height) &&
						this.WriteNumber(Names.MarginTop, item.MarginTop) &&
						this.WriteNumber(Names.MarginRight, item.MarginRight) &&
						this.WriteNumber(Names.MarginBottom, item.MarginBottom) &&
						this.WriteNumber(Names.MarginLeft, item.MarginLeft);

				case ReportDefinition.Section item:
					return this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteObject(Names.Page, item.Page) &&
						(item.PageHeader == null || this.WriteObject(Names.PageHeader, item.PageHeader)) &&
						this.WriteObject(Names.Body, item.Body) &&
						(item.PageFooter == null || this.WriteObject(Names.PageFooter, item.PageFooter));

				case ReportDefinition.Extension item:
					return this.WriteText(Names.Namespace, new(item.Namespace)) &&
						this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteNumber(Names.Revision, item.Revision) &&
						this.WriteFlag(Names.Required, item.Required) &&
						this.WriteText(Names.Value, new(item.Value));

				case ReportDefinition item:
					return this.WriteText(Names.Version, new(item.Version)) &&
						this.WriteText(Names.Name, new(item.Name)) &&
						this.WriteText(Names.Culture, new(item.Culture)) &&
						this.WriteText(Names.Title, new(item.Title)) &&
						this.WriteItems(Names.Sources, item.Sources.AsSpan()) &&
						this.WriteItems(Names.Parameters, item.Parameters.AsSpan()) &&
						this.WriteItems(Names.Datasets, item.Datasets.AsSpan()) &&
						this.WriteItems(Names.Calculations, item.Calculations.AsSpan()) &&
						this.WriteItems(Names.Resources, item.Resources.AsSpan()) &&
						(item.ReportHeader == null || this.WriteObject(Names.ReportHeader, item.ReportHeader)) &&
						this.WriteItems(Names.Sections, item.Sections.AsSpan()) &&
						(item.ReportFooter == null || this.WriteObject(Names.ReportFooter, item.ReportFooter)) &&
						this.WriteItems(Names.Extensions, item.Extensions.AsSpan());

				default:
					throw new InvalidOperationException();
			}
		}
		#endregion

		#region 嵌套类型
		private struct Frame(Member? member, int index)
		{
			public readonly Node Node = member?.Target ?? DefinitionContract.Report;
			public readonly Member? Member = member;
			public readonly int Index = index;
			public int Next;
		}
		#endregion
	}
}
