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
using Codes = Zongsoft.Reporting.Definitions.ReportDiagnostic.Codes.Compilation;

namespace Zongsoft.Reporting.Expressions;

partial class ReportExpression
{
	#region 名称与类型绑定
	private sealed class Binder(ReportDefinition definition, Scope scope, string? resultName)
	{
		internal HashSet<string> Results { get; } = new(StringComparer.Ordinal);

		internal Node Bind(Syntax syntax)
		{
			if(syntax.IsCall)
				return this.Call(syntax);
			if(syntax.Name != null)
				return this.Reference(syntax, false);

			return new(Operation.Literal, syntax.Value switch
			{
				string => FieldType.String,
				bool => FieldType.Boolean,
				long => FieldType.Int64,
				decimal => FieldType.Decimal,
				_ => null,
			}, syntax.Value);
		}

		private Node Reference(Syntax syntax, bool aggregate)
		{
			var parts = syntax.Name!.Split('.');
			if(parts is ["Globals", var global] && Enum.TryParse<BuiltinField>(global, out var field) && Enum.IsDefined(field))
			{
				if(field is BuiltinField.PageNumber or BuiltinField.TotalPages && scope != Scope.Page)
					throw new BindingException(syntax.Offset, Codes.Scope);

				return new(Operation.Global, field switch
				{
					BuiltinField.PageNumber or BuiltinField.TotalPages => FieldType.Int64,
					BuiltinField.ExecutionTime => FieldType.Instant,
					_ => FieldType.String,
				}, field);
			}

			if(parts is ["Parameters", var parameter] && definition.Parameters.TryGetValue(parameter, out var declaration))
				return new(Operation.Parameter, declaration.Type, parameter);

			if(parts is ["Fields", var column])
			{
				if(scope != (aggregate ? Scope.Group : Scope.Row))
					throw new BindingException(syntax.Offset, Codes.Scope);

				return this.Column(syntax, resultName!, column, aggregate ? Operation.Result : Operation.Field);
			}

			if(parts is ["Results", var result, var name])
			{
				if(!aggregate)
					throw new BindingException(syntax.Offset, Codes.Scope);

				return this.Column(syntax, result, name, Operation.Result);
			}

			int offset = parts is ["Parameters" or "Globals", _] ? parts[0].Length + 1 : 0;
			throw new BindingException(syntax.Offset + offset, Codes.Expression);
		}

		private Node Column(Syntax syntax, string name, string column, Operation operation)
		{
			if(!definition.TryGetResultSchema(name, out var schema))
				throw new BindingException(syntax.Offset + "Results.".Length, Codes.Expression);

			int index = schema.IndexOf(column);
			if(index < 0)
				throw new BindingException(syntax.Offset + syntax.Name!.Length - column.Length, Codes.Expression);

			this.Results.Add(name);
			return new(operation, schema.Fields[index].Type, name, index);
		}

		private Node Call(Syntax syntax)
		{
			if(!Enum.TryParse<Operation>(syntax.Name, out var operation) || operation < Operation.Concat || !Enum.IsDefined(operation))
				throw new BindingException(syntax.Offset, Codes.Expression);

			if(operation >= Operation.Count)
			{
				if(syntax.Arguments is not [{ Name: not null, IsCall: false } reference])
					throw new BindingException(syntax.Offset, Codes.Type);

				var field = this.Reference(reference, true);
				if(field.Operation != Operation.Result || operation != Operation.Count && !Numeric(field.Type))
					throw new BindingException(reference.Offset, Codes.Type);

				return new(operation, operation == Operation.Count ? FieldType.Int64 : FieldType.Decimal,
					reference.Name.StartsWith("Fields.", StringComparison.Ordinal), arguments: [field]);
			}

			var arguments = syntax.Arguments.Select(this.Bind).ToImmutableArray();
			var type = operation switch
			{
				Operation.Concat when arguments.Length > 0 => FieldType.String,
				Operation.Format when arguments is [_, { Type: FieldType.String }] => FieldType.String,
				Operation.If when arguments is [{ Type: FieldType.Boolean }, var a, var b] && Compatible(a, b) => Common(a, b),
				Operation.Coalesce when arguments is [var a, var b] && Compatible(a, b) => Common(a, b),
				Operation.IsNull when arguments.Length == 1 => FieldType.Boolean,
				Operation.Equal when arguments is [var a, var b] && Compatible(a, b) => FieldType.Boolean,
				Operation.GreaterThan when arguments is [var a, var b] && Numeric(a.Type) && Numeric(b.Type) => FieldType.Boolean,
				Operation.Add or Operation.Subtract or Operation.Multiply or Operation.Divide
					when arguments is [var a, var b] && Numeric(a.Type) && Numeric(b.Type) => FieldType.Decimal,
				_ => throw new BindingException(syntax.Offset, Codes.Type),
			};

			return new(operation, type, arguments: arguments);
		}

		private static bool Numeric(FieldType? type) => type is FieldType.Int64 or FieldType.Decimal;

		private static bool Compatible(Node left, Node right) => left.Type == null || right.Type == null ||
			left.Type == right.Type || Numeric(left.Type) && Numeric(right.Type);

		private static FieldType? Common(Node left, Node right) => left.Type == FieldType.Decimal || right.Type == FieldType.Decimal ?
			FieldType.Decimal : left.Type ?? right.Type;
	}
	#endregion
}
