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
using Zongsoft.Reporting.Definitions;

using Error = Zongsoft.Reporting.Definitions.DefinitionScalar.Error;
using Kind = Zongsoft.Reporting.Definitions.DefinitionScalar.Kind;

namespace Zongsoft.Reporting.Tests.Definitions;

public class DefinitionScalarTests
{
	#region 结构表
	[Fact]
	public void ContractContainsAllReachableNodesAndKinds()
	{
		var nodes = new HashSet<DefinitionContract.Node>();
		var kinds = new HashSet<Kind>();

		Visit(DefinitionContract.Report);
		Assert.Equal(39, nodes.Count);
		Assert.Equal(7, nodes.Count(node => node.IsChoice));
		Assert.Equal(157, nodes.Sum(node => node.Members.Length));
		Assert.Equal(13, nodes.Max(node => node.Members.Length));
		Assert.Equal(Enum.GetValues<Kind>().Order(), kinds.Order());

		void Visit(DefinitionContract.Node node)
		{
			if(!nodes.Add(node))
				return;

			foreach(var member in node.Members)
			{
				if(member.Scalar is { } kind)
					kinds.Add(kind);
				else
					Visit(member.Target!);
			}
		}
	}
	#endregion

	#region 标量
	[Fact]
	public void StructureUsesExactTokensAndLimits()
	{
		Check(Kind.ResultIndex, "0", Error.None);
		Check(Kind.Size, "0", Error.Range);
		Check(Kind.Size, "10000001", Error.Range);
		Check(Kind.Offset, "-0", Error.Lexical);
		Check(Kind.Revision, "01", Error.Lexical);
		Check(Kind.Revision, "2147483648", Error.Range);
		Check(Kind.Precision, "29", Error.Range);
		Check(Kind.Boolean, "True", Error.Lexical);
		Check(Kind.True, "false", Error.Lexical);
		Check(Kind.Aggregate, "avg", Error.None);
		Check(Kind.CalculationAggregate, "avg", Error.Lexical);
		Check(Kind.Label, " ", Error.Lexical);
		Check(Kind.Literal, "\ud800", Error.Character);
		Check(Kind.Text, "x\0", Error.Character);
		Check(Kind.Text, new string('x', 65537), Error.Limit);
		Check(Kind.Label, new string('x', 255) + "\r\n", Error.None);
		Check(Kind.Version, "0.02", Error.Lexical);
		Check(Kind.Version, "0.2.0", Error.Lexical);

		static void Check(Kind kind, string text, Error expected)
		{
			Assert.Equal(expected == Error.None, DefinitionScalar.TryParse(kind, text, out _, out var error));
			Assert.Equal(expected, error);
		}
	}

	[Theory]
	[InlineData(FieldType.Int64, "-9223372036854775808", "-9223372036854775808")]
	[InlineData(FieldType.Int64, "-0", "0")]
	[InlineData(FieldType.Decimal, "1.230", "1.230")]
	[InlineData(FieldType.Decimal, "-0.00", "0.00")]
	[InlineData(FieldType.Decimal, "0.0000000000000000000000000001", "0.0000000000000000000000000001")]
	[InlineData(FieldType.Boolean, "false", "false")]
	[InlineData(FieldType.Date, "2024-02-29", "2024-02-29")]
	[InlineData(FieldType.Instant, "2024-02-29T01:02:03.1200+05:30", "2024-02-29T01:02:03.12+05:30")]
	[InlineData(FieldType.Instant, "2026-01-01T00:00:00-00:00", "2026-01-01T00:00:00Z")]
	[InlineData(FieldType.Instant, "2026-01-01T00:00:00.0000001Z", "2026-01-01T00:00:00.0000001Z")]
	public void LiteralsRoundTrip(FieldType type, string source, string expected)
	{
		Assert.True(DefinitionScalar.TryParseLiteral(type, source, out var value, out _));
		Assert.True(DefinitionScalar.TryFormatLiteral(type, value, out var text, out _));
		Assert.Equal(expected, text);
	}

	[Fact]
	public void InvalidLiteralsAreNeverRoundedOrCoerced()
	{
		Check(FieldType.Int64, "9223372036854775808", Error.Range);
		Check(FieldType.Decimal, "1.0e2", Error.Lexical);
		Check(FieldType.Decimal, "1.0000000000000000000000000000", Error.Precision);
		Check(FieldType.Decimal, "01.2", Error.Lexical);
		Check(FieldType.Date, "2026-02-29", Error.Range);
		Check(FieldType.Instant, "2026-01-01T00:00:00", Error.Lexical);
		Check(FieldType.Instant, "2026-01-01T00:00:00.12345678Z", Error.Precision);
		Check(FieldType.Instant, "2026-01-01T00:00:00+14:01", Error.Range);
		Check(FieldType.Instant, "0001-01-01T00:00:00+01:00", Error.Range);
		Assert.False(DefinitionScalar.TryFormatLiteral(FieldType.Decimal, decimal.MaxValue, out _, out var error));
		Assert.Equal(Error.Precision, error);

		static void Check(FieldType type, string text, Error expected)
		{
			Assert.False(DefinitionScalar.TryParseLiteral(type, text, out _, out var error));
			Assert.Equal(expected, error);
		}
	}
	#endregion
}
