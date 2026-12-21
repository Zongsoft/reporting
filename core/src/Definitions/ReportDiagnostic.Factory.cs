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

namespace Zongsoft.Reporting.Definitions;

partial class ReportDiagnostic
{
	/// <summary>在发现问题时创建诊断，固定规则归属并取得当前界面语言的消息。</summary>
	internal static class Factory
	{
		#region 结构构造
		private static ReportDiagnostic Build(string code, string path, string message, string? relatedPath = null) =>
			new(code, ReportDiagnosticStage.Build, ReportDiagnosticSeverity.Error, path, message, relatedPath);

		public static ReportDiagnostic Title() =>
			Build(Codes.Build.Title, nameof(ReportDefinition.Title), Properties.Resources.Definition_InvalidLabel_Message);

		public static ReportDiagnostic Culture() =>
			Build(Codes.Build.Culture, nameof(ReportDefinition.Culture), Properties.Resources.Definition_InvalidCulture_Message);

		public static ReportDiagnostic Required(string path) =>
			Build(Codes.Build.Required, path, Properties.Resources.Definition_Required_Message);

		public static ReportDiagnostic Duplicate(string path, string first) =>
			Build(Codes.Build.Duplicate, path, Properties.Resources.Definition_Duplicate_Message, first);

		public static ReportDiagnostic ParameterDefault(string path, string relatedPath) =>
			Build(Codes.Build.ParameterDefault, path, Properties.Resources.Parameter_InvalidDefault_Message, relatedPath);

		public static ReportDiagnostic FieldPrecision(string path, string relatedPath, ResultSchema.PrecisionError error) =>
			Build(Codes.Build.FieldPrecision, path, error switch
			{
				ResultSchema.PrecisionError.NotDecimal => Properties.Resources.Schema_DecimalOnly_Message,
				ResultSchema.PrecisionError.MissingPrecision or ResultSchema.PrecisionError.InvalidPrecision or
				ResultSchema.PrecisionError.MissingScale or ResultSchema.PrecisionError.ScaleExceedsPrecision => Properties.Resources.Schema_PrecisionConflict_Message,
				_ => throw new ArgumentOutOfRangeException(nameof(error)),
			}, relatedPath);

		public static ReportDiagnostic UnusedParameter(string path) =>
			Build(Codes.Build.UnusedParameter, path, Properties.Resources.SharedDataset_UnusedParameter_Message);

		public static ReportDiagnostic PageMargin(string path, string relatedPath) =>
			Build(Codes.Build.PageMargin, path, Properties.Resources.Definition_PageMargin_Message, relatedPath);
		#endregion

		#region 离线校验
		private static ReportDiagnostic Validation(string code, string path, string message, string? relatedPath = null) =>
			new(code, ReportDiagnosticStage.Validation, ReportDiagnosticSeverity.Error, path, message, relatedPath);

		public static ReportDiagnostic Source(string path) =>
			Validation(Codes.Validation.Source, path, Properties.Resources.Definition_Unresolved_Message);

		public static ReportDiagnostic TableArguments(string path) =>
			Validation(Codes.Validation.TableArguments, path, Properties.Resources.Query_TableArguments_Message);

		public static ReportDiagnostic Parameter(string path) =>
			Validation(Codes.Validation.Parameter, path, Properties.Resources.Definition_Unresolved_Message);

		public static ReportDiagnostic OptionalMapping(string path, string relatedPath) =>
			Validation(Codes.Validation.OptionalMapping, path, Properties.Resources.Query_OptionalMapping_Message, relatedPath);

		public static ReportDiagnostic InputOrder(string path, string? relatedPath = null) =>
			Validation(Codes.Validation.InputOrder, path, Properties.Resources.Definition_InputOrder_Message, relatedPath);

		public static ReportDiagnostic Field(string path, string? relatedPath = null) =>
			Validation(Codes.Validation.Field, path, Properties.Resources.Definition_Field_Message, relatedPath);

		public static ReportDiagnostic Aggregate(string path, string? relatedPath = null) =>
			Validation(Codes.Validation.Aggregate, path, Properties.Resources.Definition_Field_Message, relatedPath);

		public static ReportDiagnostic Resource(string path) =>
			Validation(Codes.Validation.Resource, path, Properties.Resources.Definition_Unresolved_Message);

		public static ReportDiagnostic Result(string path) =>
			Validation(Codes.Validation.Result, path, Properties.Resources.Definition_Unresolved_Message);

		public static ReportDiagnostic Page(string path, string? relatedPath = null) =>
			Validation(Codes.Validation.Page, path, Properties.Resources.Definition_Layout_Message, relatedPath);

		public static ReportDiagnostic Box(string path) =>
			Validation(Codes.Validation.Box, path, Properties.Resources.Definition_Layout_Message);

		public static ReportDiagnostic ColumnWidth(string path) =>
			Validation(Codes.Validation.ColumnWidth, path, Properties.Resources.Definition_Layout_Message);
		#endregion

		#region 计划编译
		public static ReportDiagnostic Expression(string path, string code, int offset)
		{
			var message = code switch
			{
				Codes.Compilation.Scope => Properties.Resources.Expression_Scope_Message,
				Codes.Compilation.Type => Properties.Resources.Expression_Type_Message,
				_ => Properties.Resources.Expression_Invalid_Message,
			};

			return new(code, ReportDiagnosticStage.Compilation, ReportDiagnosticSeverity.Error, path, string.Format(message, offset + 1)) { Offset = offset };
		}

		public static ReportDiagnostic Missing(string path) =>
			new(Codes.Compilation.Missing, ReportDiagnosticStage.Compilation, ReportDiagnosticSeverity.Error, path, Properties.Resources.Compilation_Missing_Message);

		public static ReportDiagnostic Revision(string path) =>
			new(Codes.Compilation.Revision, ReportDiagnosticStage.Compilation, ReportDiagnosticSeverity.Error, path, Properties.Resources.Compilation_Revision_Message);

		public static ReportDiagnostic Contract(string path, string? relatedPath = null) =>
			new(Codes.Compilation.Contract, ReportDiagnosticStage.Compilation, ReportDiagnosticSeverity.Error, path, Properties.Resources.Compilation_Contract_Message, relatedPath);
		#endregion

		#region 查询绑定
		private static ReportDiagnostic Binding(string code, string path, string message, string? relatedPath = null) =>
			new(code, ReportDiagnosticStage.Binding, ReportDiagnosticSeverity.Error, path, message, relatedPath);

		public static ReportDiagnostic Dataset() =>
			Binding(Codes.Binding.Dataset, nameof(ReportDefinition.Datasets), Properties.Resources.Definition_Unresolved_Message);

		public static ReportDiagnostic Supplied(string path) =>
			Binding(Codes.Binding.Supplied, path, Properties.Resources.Query_NotApplicable_Message);

		public static ReportDiagnostic Target(string path) =>
			Binding(Codes.Binding.Target, path, Properties.Resources.Query_InvalidTarget_Message);

		public static ReportDiagnostic Argument(string path, string relatedPath) =>
			Binding(Codes.Binding.Argument, path, Properties.Resources.Query_IncompatibleArgument_Message, relatedPath);

		public static ReportDiagnostic MissingArgument(string path, string relatedPath) =>
			Binding(Codes.Binding.MissingArgument, path, Properties.Resources.Query_ArgumentRequired_Message, relatedPath);

		public static ReportDiagnostic Schema(string path) =>
			Binding(Codes.Binding.Schema, path, Properties.Resources.Query_SchemaMismatch_Message, "Descriptor.Schema");
		#endregion

		#region 文件格式
		private static ReportDiagnostic Format(string code, string path, string message, string? relatedPath = null) =>
			new(code, ReportDiagnosticStage.Format, ReportDiagnosticSeverity.Error, path, message, relatedPath);

		public static ReportDiagnostic FormatScalar(string path, DefinitionScalar.Kind kind, DefinitionScalar.Error error) => error switch
		{
			DefinitionScalar.Error.Type => FormatType(path),
			DefinitionScalar.Error.Lexical => FormatLexical(path),
			DefinitionScalar.Error.Range => FormatRange(path),
			DefinitionScalar.Error.Precision => FormatPrecision(path),
			DefinitionScalar.Error.Character => FormatCharacter(path),
			DefinitionScalar.Error.Limit => FormatTextLimit(path, DefinitionScalar.GetLimit(kind)),
			_ => throw new ArgumentOutOfRangeException(nameof(error)),
		};

		public static ReportDiagnostic FormatMismatch() =>
			Format(Codes.Format.Mismatch, string.Empty, Properties.Resources.Definition_Format_Mismatch_Message);

		public static ReportDiagnostic FormatEncoding(string path = "") =>
			Format(Codes.Format.Encoding, path, Properties.Resources.Definition_Format_Encoding_Message);

		public static ReportDiagnostic FormatSyntax(string path = "") =>
			Format(Codes.Format.Syntax, path, Properties.Resources.Definition_Format_Syntax_Message);

		public static ReportDiagnostic FormatRoot() =>
			Format(Codes.Format.Root, string.Empty, Properties.Resources.Definition_Format_Root_Message);

		public static ReportDiagnostic FormatNamespace(string path) =>
			Format(Codes.Format.Namespace, path, Properties.Resources.Definition_Format_Namespace_Message);

		public static ReportDiagnostic FormatVersionMissing() =>
			Format(Codes.Format.VersionMissing, nameof(ReportDefinition.Version), Properties.Resources.Definition_Format_VersionMissing_Message);

		public static ReportDiagnostic FormatVersionInvalid() =>
			Format(Codes.Format.VersionInvalid, nameof(ReportDefinition.Version), Properties.Resources.Definition_Format_VersionInvalid_Message);

		public static ReportDiagnostic FormatVersionConflict() =>
			Format(Codes.Format.VersionConflict, nameof(ReportDefinition.Version), Properties.Resources.Definition_Format_VersionConflict_Message);

		public static ReportDiagnostic FormatVersionUnsupported(Version actual, Version supported) =>
			Format(Codes.Format.VersionUnsupported, nameof(ReportDefinition.Version), string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_VersionUnsupported_Message, actual, supported));

		public static ReportDiagnostic FormatUnknown(string path) =>
			Format(Codes.Format.Unknown, path, Properties.Resources.Definition_Format_Unknown_Message);

		public static ReportDiagnostic FormatDuplicate(string path, string? member = null) =>
			Format(Codes.Format.Duplicate, path,
				member == null ? Properties.Resources.Definition_Format_DuplicateUnknown_Message :
					string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_Duplicate_Message, member), path);

		public static ReportDiagnostic FormatRequired(string path, string member) =>
			Format(Codes.Format.Required, path, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_Required_Message, member));

		public static ReportDiagnostic FormatChoice(string path, string? relatedPath = null) =>
			Format(Codes.Format.Choice, path, Properties.Resources.Definition_Format_Choice_Message, relatedPath);

		public static ReportDiagnostic FormatOrder(string path, string member) =>
			Format(Codes.Format.Order, path, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_Order_Message, member));

		public static ReportDiagnostic FormatType(string path) =>
			Format(Codes.Format.Type, path, Properties.Resources.Definition_Format_Type_Message);

		public static ReportDiagnostic FormatLexical(string path) =>
			Format(Codes.Format.Lexical, path, Properties.Resources.Definition_Format_Lexical_Message);

		public static ReportDiagnostic FormatPrecision(string path) =>
			Format(Codes.Format.Precision, path, Properties.Resources.Definition_Format_Precision_Message);

		public static ReportDiagnostic FormatRange(string path) =>
			Format(Codes.Format.Range, path, Properties.Resources.Definition_Format_Range_Message);

		public static ReportDiagnostic FormatCharacter(string path) =>
			Format(Codes.Format.Character, path, Properties.Resources.Definition_Format_Character_Message);

		public static ReportDiagnostic FormatLimit(int limit) =>
			Format(Codes.Format.Limit, string.Empty, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_Limit_Message, limit));

		public static ReportDiagnostic FormatIncomplete() =>
			Format(Codes.Format.Incomplete, string.Empty, Properties.Resources.Definition_Format_Incomplete_Message);

		public static ReportDiagnostic FormatTextLimit(string path, int limit) =>
			Format(Codes.Format.Limit, path, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_TextLimit_Message, limit));

		public static ReportDiagnostic FormatCollectionLimit(string path, int limit) =>
			Format(Codes.Format.Limit, path, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_CollectionLimit_Message, limit));

		public static ReportDiagnostic FormatNodeLimit(string path, int limit) =>
			Format(Codes.Format.Limit, path, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_NodeLimit_Message, limit));

		public static ReportDiagnostic FormatDepthLimit(string path, int limit) =>
			Format(Codes.Format.Limit, path, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_DepthLimit_Message, limit));

		public static ReportDiagnostic FormatEmptyCollection(string path, string member) =>
			Format(Codes.Format.Required, path, string.Format(CultureInfo.InvariantCulture, Properties.Resources.Definition_Format_EmptyCollection_Message, member));
		#endregion
	}
}
