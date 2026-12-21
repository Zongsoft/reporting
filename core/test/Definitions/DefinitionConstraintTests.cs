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

using Parameter = Zongsoft.Reporting.Definitions.ReportDefinition.Parameter;
using PageSettings = Zongsoft.Reporting.Definitions.ReportDefinition.Section.PageSettings;

namespace Zongsoft.Reporting.Tests.Definitions;

public class DefinitionConstraintTests
{
	#region 标量约束
	[Fact]
	public void SharedPredicatesPreserveTheConstructorContract()
	{
		Assert.True(DefinitionUtility.IsName(new string('x', 64)));
		Assert.False(DefinitionUtility.IsName(new string('x', 65)));
		Assert.True(DefinitionUtility.IsReference("catalog/orders:items.1"));
		Assert.False(DefinitionUtility.IsReference(new string('x', 161)));
		Assert.False(DefinitionUtility.IsName("catalog/orders"));
		Assert.True(DefinitionUtility.IsColor("#aB901F"));
		Assert.False(DefinitionUtility.IsColor("#GG0000"));
		Assert.False(DefinitionUtility.IsText("  "));
		Assert.True(DefinitionUtility.IsText(new string('x', 65536)));
		Assert.True(ReportDefinition.Resource.IsMediaType("Image/JPEG"));
		Assert.False(ReportDefinition.Resource.IsMediaType("image/gif"));
		Assert.True(ReportDefinition.Calculation.Measure.IsAggregate(AggregateFunction.Sum));
		Assert.False(ReportDefinition.Calculation.Measure.IsAggregate(AggregateFunction.Average));
		Assert.Equal(1023, new QueryRequest.Command("daily", 1023).ResultIndex);

		Assert.Throws<ArgumentException>("name", () => new Parameter("bad name", "", (FieldType)99, true, true, null));
		Assert.Throws<ArgumentException>("label", () => new Parameter("p", "", (FieldType)99, true, true, null));
		Assert.Throws<ArgumentOutOfRangeException>("type", () => new Parameter("p", "P", (FieldType)99, true, true, null));
		Assert.Throws<ArgumentNullException>("text", () => new QueryRequest.Script("sql", null!));
		Assert.Throws<ArgumentException>("text", () => new QueryRequest.Script("sql", " "));
		Assert.Throws<ArgumentOutOfRangeException>("text", () => new QueryRequest.Script("sql", new string('x', 65537)));
		Assert.Throws<ArgumentOutOfRangeException>("fontSize", () => new ComponentDefinition.StyleSettings(fontSize: 0));
		Assert.Throws<ArgumentException>("mediaType", () => new ReportDefinition.Resource("logo", "image/gif", new("logo", 1)));
		Assert.Throws<ArgumentOutOfRangeException>("resultIndex", () => new QueryRequest.Command("daily", 1024));
		Assert.Throws<ArgumentOutOfRangeException>("aggregate", () => new ReportDefinition.Calculation.Measure("x", AggregateFunction.Average));
	}

	[Fact]
	public void DefaultRulesDistinguishOmissionNullAndBoxedTypes()
	{
		foreach(var required in new[] { false, true })
		{
			foreach(var nullable in new[] { false, true })
			{
				var omitted = new Parameter("p", "P", FieldType.Int64, required, nullable);
				Assert.False(omitted.HasDefaultValue);

				Check(null, nullable ? Parameter.DefaultError.None : Parameter.DefaultError.NotNullable);
				Check(1L, Parameter.DefaultError.None);
				Check(1, Parameter.DefaultError.TypeMismatch);

				void Check(object? value, Parameter.DefaultError expected)
				{
					if(required)
						expected = Parameter.DefaultError.Required;

					Assert.Equal(expected, Parameter.CheckDefault(FieldType.Int64, required, nullable, value));

					if(expected == Parameter.DefaultError.None)
					{
						var parameter = new Parameter("p", "P", FieldType.Int64, required, nullable, value);
						Assert.True(parameter.HasDefaultValue);
						Assert.Same(value, parameter.DefaultValue);
					}
					else
						Assert.Throws<ArgumentException>("defaultValue", () => new Parameter("p", "P", FieldType.Int64, required, nullable, value));
				}
			}
		}
	}

	[Fact]
	public void PrecisionRulesPreserveTheOptionalDescriptorConstraint()
	{
		Check(FieldType.String, null, null, ResultSchema.PrecisionError.None);
		Check(FieldType.String, 18, null, ResultSchema.PrecisionError.NotDecimal);
		Check(FieldType.Int64, null, 0, ResultSchema.PrecisionError.NotDecimal);
		Check(FieldType.Decimal, null, null, ResultSchema.PrecisionError.MissingPrecision);
		Check(FieldType.Decimal, null, 2, ResultSchema.PrecisionError.MissingPrecision);
		Check(FieldType.Decimal, 0, 0, ResultSchema.PrecisionError.InvalidPrecision);
		Check(FieldType.Decimal, 29, 0, ResultSchema.PrecisionError.InvalidPrecision);
		Check(FieldType.Decimal, 18, null, ResultSchema.PrecisionError.MissingScale);
		Check(FieldType.Decimal, 2, 3, ResultSchema.PrecisionError.ScaleExceedsPrecision);
		Check(FieldType.Decimal, 1, 0, ResultSchema.PrecisionError.None);
		Check(FieldType.Decimal, 28, 28, ResultSchema.PrecisionError.None);

		static void Check(FieldType type, byte? precision, byte? scale, ResultSchema.PrecisionError expected)
		{
			var field = new ResultField("x", "X", type, false, FieldRole.Detail, precision, scale);
			Assert.Equal(expected, ResultSchema.CheckPrecision(type, precision, scale));

			if(expected == ResultSchema.PrecisionError.None)
				Assert.Same(field, Assert.Single(new ResultSchema([field]).Fields));
			else
				Assert.Throws<ArgumentException>("fields", () => new ResultSchema([field]));

			if(expected == ResultSchema.PrecisionError.None || (precision == null && scale == null))
			{
				var target = new QueryDescriptor.Parameter("x", type, false, precision: precision, scale: scale);
				Assert.Equal(precision, target.Precision);
				Assert.Equal(scale, target.Scale);
			}
			else
				Assert.Throws<ArgumentException>("precision", () => new QueryDescriptor.Parameter("x", type, false, precision: precision, scale: scale));
		}
	}

	[Fact]
	public void MarginsAreCheckedBeforeLayoutWithoutOverflow()
	{
		Assert.True(PageSettings.Fits(100, 49, 50));
		Assert.False(PageSettings.Fits(100, 50, 50));
		Assert.False(PageSettings.Fits(100, int.MaxValue, int.MaxValue));
		Assert.Null(Assert.Throws<ArgumentException>(() => new PageSettings(100, 100, 0, 50, 0, 50)).ParamName);
		Assert.Null(Assert.Throws<ArgumentException>(() => new PageSettings(100, 100, 50, 0, 50, 0)).ParamName);
		Assert.Throws<ArgumentOutOfRangeException>("marginRight", () => new PageSettings(100, 100, 50, -1, 50, 0));
		Assert.Equal(10000001, new PageSettings(10000001, 100).Width);
	}
	#endregion

	#region 构造限额
	[Theory]
	[InlineData(0, 0, false)]
	[InlineData(0, 1, true)]
	[InlineData(99, 98, false)]
	[InlineData(99, 99, false)]
	[InlineData(99, 100, true)]
	[InlineData(99, 101, true)]
	public void TruncationNeedsAnAdditionalIssue(int limit, int count, bool expected)
	{
		var builder = ReportSamples.Create();
		var parameter = new Parameter("p", "P", FieldType.String, false, true);

		for(int i = 0; i <= count; i++)
			builder.Parameters.Add(parameter);

		Assert.Equal(count == 0, builder.TryBuildCore(limit, TestContext.Current.CancellationToken, out var definition, out var issues, out var truncated));
		Assert.Equal(expected, truncated);
		Assert.Equal(count == 0, definition != null);
		Assert.False(issues.IsDefault);
		Assert.Equal(Math.Min(limit, count), issues.Length);
		Assert.All(issues, (item, index) =>
		{
			Assert.Equal(ReportDiagnostic.Codes.Build.Duplicate, item.Code);
			Assert.Equal($"Parameters[{index + 1}].Name", item.Path);
			Assert.Equal("Parameters[0].Name", item.RelatedPath);
		});

		Assert.Equal(count == 0, builder.TryBuild(out _, out var all));
		Assert.Equal(count, all.Length);
	}

	[Fact]
	public void LimitedCheckKeepsGlobalOrderAndCanBeRetried()
	{
		var builder = ReportSamples.Create();
		builder.Title = "";
		builder.Culture = "x_";
		builder.Parameters.Add(null!);
		builder.Datasets.Add(new("total", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Calculations.Add(ReportSamples.Compare("total", "a", "b"));
		builder.Calculations.Add(ReportSamples.Compare("total", "c", "d"));
		builder.ReportFooter = new(10, [ReportSamples.Text("heading")]);
		builder.Extensions.Add(new("ns", "x", 1, false, ""));
		builder.Extensions.Add(new("ns2", "x", 1, false, ""));
		builder.Extensions.Add(new("ns", "x", 2, false, ""));

		Assert.False(builder.TryBuild(out _, out var all));
		Assert.Equal(["Title", "Culture", "Parameters[0]", "Calculations[0].Name", "Calculations[1].Name",
			"ReportFooter.Items[0].Name", "Extensions[2].Name"], all.Select(issue => issue.Path));
		Assert.Equal("Datasets[0].Name", all[3].RelatedPath);
		Assert.Equal("Datasets[0].Name", all[4].RelatedPath);
		Assert.Equal("Extensions[0].Name", all[6].RelatedPath);

		for(int limit = 0; limit <= all.Length; limit++)
		{
			Assert.False(builder.TryBuildCore(limit, TestContext.Current.CancellationToken, out var definition, out var issues, out var truncated));
			Assert.Null(definition);
			Assert.Equal(limit < all.Length, truncated);
			Assert.Equal(all.Take(limit).Select(item => (item.Code, item.Path, item.RelatedPath)),
				issues.Select(item => (item.Code, item.Path, item.RelatedPath)));
		}
	}

	[Fact]
	public void CancellationAndInvalidLimitsDoNotPoisonTheBuilder()
	{
		var builder = ReportSamples.Create();
		var token = new CancellationToken(true);
		var cancellation = Assert.Throws<OperationCanceledException>(() => builder.TryBuildCore(null, token, out _, out _, out _));
		Assert.Equal(token, cancellation.CancellationToken);
		Assert.Throws<ArgumentOutOfRangeException>("limit", () => builder.TryBuildCore(-1, TestContext.Current.CancellationToken, out _, out _, out _));
		Assert.True(builder.TryBuildCore(0, TestContext.Current.CancellationToken, out var definition, out var issues, out var truncated));
		Assert.NotNull(definition);
		Assert.False(truncated);
		Assert.Empty(issues);
	}

	[Fact]
	public void CollectionsKeepTheirOwnNullAndEmptyRules()
	{
		Assert.Throws<ArgumentException>("fields", () => new ResultSchema(default(ImmutableArray<ResultField>)));
		Assert.Throws<ArgumentNullException>("field", () => new ResultSchema([null!]));
		Assert.Throws<ArgumentException>("items", () => new ReportDefinition.Band(1, [null!]));
		Assert.Throws<ArgumentNullException>("argument", () => new DatasetBinding.Shared("shared", 1, [null!]));
		Assert.True(new DatasetBinding.Shared("shared", 1, default(ImmutableArray<QueryArgument>)).Arguments.IsEmpty);
	}
	#endregion
}
