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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Tests.Data;

public class ResultSchemaTests
{
	private static readonly ResultField _amount = Amount();

	private static ResultField Amount(string name = "amount", FieldType type = FieldType.Decimal, bool nullable = false,
		byte? precision = 18, byte? scale = 2) => new(name, "实际金额", type, nullable, FieldRole.Measure, precision, scale);

	[Fact]
	public void SchemaPreservesOrderAndCaseAndRejectsDuplicateNames()
	{
		var fields = new[] { _amount, Amount("Amount") };
		var schema = new ResultSchema(fields);
		fields[0] = fields[1];
		Assert.Equal("amount", schema.Fields[0].Name);
		Assert.Equal("Amount", schema.Fields[1].Name);
		Assert.Throws<ArgumentException>(() => new ResultSchema(fields));
	}

	[Fact]
	public void EqualFieldsInTheSameOrderGiveEqualSchemasDatasetsAndSnapshots()
	{
		var first = new ResultSchema([Amount(), Amount("target")]);
		var copy = new ResultSchema([Amount(), Amount("target")]);
		var binding = new DatasetBinding.Supplied("rows");

		Assert.True(first == copy);
		Assert.True(first.Equals((object)copy));
		Assert.True(first != null);
		Assert.False(copy.Equals(null));
		Assert.Equal(first.GetHashCode(), copy.GetHashCode());
		Assert.Contains(copy, new HashSet<ResultSchema> { first });
		Assert.True(new DatasetDefinition("result", binding, first) == new DatasetDefinition("result", binding, copy));
		Assert.True(new SnapshotResult("result", first, 4) == new SnapshotResult("result", copy, 4));
		Assert.True(first != new ResultSchema(copy.Fields.Reverse()));
		Assert.NotEqual(first, new ResultSchema([Amount()]));
		Assert.NotEqual(first, new ResultSchema([Amount(nullable: true), Amount("target")]));
		Assert.NotEqual(first, new ResultSchema([Amount(scale: 3), Amount("target")]));
	}

	[Fact]
	public void QueryCompatibilityIgnoresPresentationMetadataButSchemaEqualityIncludesIt()
	{
		var expected = new ResultSchema([_amount]);
		var relabeled = new ResultSchema([new("amount", "合计", FieldType.Decimal, false, FieldRole.Measure, 18, 2)]);
		var reclassified = new ResultSchema([new("amount", "实际金额", FieldType.Decimal, false, FieldRole.Detail, 18, 2)]);
		var builder = ReportDefinition.CreateBuilder("test", "Test", "en-US", ReportDefinition.CurrentVersion);
		builder.Sections.Add(new("main", new(10, 10), new(10, [new ComponentDefinition.Line("rule", new(0, 0, 10, 1), "#000000")])));
		builder.Datasets.Add(new("result", new DatasetBinding.Shared("shared/data", 1), expected));
		var report = builder.Build();

		foreach(var actual in new[] { relabeled, reclassified })
		{
			Assert.NotEqual(expected, actual);
			Assert.Empty(QueryBinder.Validate(report, "result", new([], actual)));
		}
	}

	[Fact]
	public void DecimalRequiresPrecisionAndScale()
	{
		Assert.Throws<ArgumentException>(() => new ResultSchema([Amount(precision: null)]));
		Assert.Throws<ArgumentException>(() => new ResultSchema([Amount(scale: 19)]));
		Assert.Throws<ArgumentException>(() => new ResultSchema([Amount(type: FieldType.String)]));
	}

	[Fact]
	public void DecimalValuesMustFitWithoutRounding()
	{
		var schema = new ResultSchema([Amount(precision: 3, scale: 2)]);
		var batch = new RecordBatch(schema, [[9.99m], [-9.99m], [1.230m], [0m]]);
		Assert.Equal(3, Assert.IsType<decimal>(batch.Rows[2][0]).Scale);

		foreach(var amount in new[] { 10.00m, -10m, 1.234m, 12.345m, -0.001m, decimal.MaxValue, decimal.MinValue })
			Assert.Throws<ArgumentException>(() => new RecordBatch(schema, [[amount]]));
	}

	[Fact]
	public void DecimalLimitsHandleFullPrecisionAndNullableFractions()
	{
		var fraction = new ResultSchema([Amount(nullable: true, precision: 28, scale: 28)]);
		var integer = new ResultSchema([Amount(precision: 28, scale: 0)]);
		var batch = new RecordBatch(fraction, [[0.9999999999999999999999999999m], [null]]);
		Assert.Null(batch.Rows[1][0]);
		Assert.Throws<ArgumentException>(() => new RecordBatch(fraction, [[1m]]));
		Assert.Single(new RecordBatch(integer, [[9999999999999999999999999999m]]).Rows);
		Assert.Throws<ArgumentException>(() => new RecordBatch(integer, [[10000000000000000000000000000m]]));
		Assert.Throws<ArgumentException>(() => new RecordBatch(integer, [[0.1m]]));
	}

	[Fact]
	public void RowsMatchTheDeclaredFields()
	{
		var schema = new ResultSchema([_amount]);
		Assert.Empty(new RecordBatch(schema, []).Rows);
		Assert.Equal(12m, new RecordBatch(schema, [[12m]]).Rows[0][0]);
		Assert.Throws<ArgumentException>(() => new RecordBatch(schema, [[null]]));
		Assert.Throws<ArgumentException>(() => new RecordBatch(schema, [["12"]]));
		Assert.Throws<ArgumentException>(() => new RecordBatch(schema, [[12m, 13m]]));
	}
}
