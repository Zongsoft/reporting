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

using Zongsoft.Reporting.Expressions;

namespace Zongsoft.Reporting.Tests.Expressions;

public class ReportExpressionParserTests
{
	#region 语法树
	[Fact]
	public void PreservesNamesOffsetsAndArgumentOrder()
	{
		const string TEXT = " \tEqual (\r\n Add(Results.daily-sales.net-total, -2), Divide(Parameters._a1, Reports.Zero()) ) ";
		var root = ReportExpression.Parse(TEXT);
		Assert.True(root.IsCall);
		Assert.Equal(2, root.Offset);
		Assert.Equal("Equal", root.Name);
		Assert.Null(root.Value);
		Assert.Equal(2, root.Arguments.Length);

		var add = root.Arguments[0];
		Assert.True(add.IsCall);
		Assert.Equal("Add", add.Name);
		Assert.Equal(TEXT.IndexOf("Add", StringComparison.Ordinal), add.Offset);
		Assert.Equal(2, add.Arguments.Length);
		var reference = add.Arguments[0];
		Assert.False(reference.IsCall);
		Assert.Equal("Results.daily-sales.net-total", reference.Name);
		Assert.Null(reference.Value);
		Assert.True(reference.Arguments.IsEmpty);
		Assert.Equal(-2L, add.Arguments[1].Value);

		var divide = root.Arguments[1];
		Assert.Equal("Divide", divide.Name);
		Assert.Equal("Parameters._a1", divide.Arguments[0].Name);
		var call = divide.Arguments[1];
		Assert.Equal("Reports.Zero", call.Name);
		Assert.True(call.IsCall);
		Assert.True(call.Arguments.IsEmpty);
	}

	[Fact]
	public void DistinguishesLiteralNullFromReferencesAndCalls()
	{
		var values = ReportExpression.Parse("F(null, true, false, Fields.null, Null, Null())").Arguments;
		Assert.Null(values[0].Name);
		Assert.Null(values[0].Value);
		Assert.False(values[0].IsCall);
		Assert.True(values[0].Arguments.IsEmpty);
		Assert.Equal(true, values[1].Value);
		Assert.Equal(false, values[2].Value);
		Assert.Equal("Fields.null", values[3].Name);
		Assert.False(values[4].IsCall);
		Assert.True(values[5].IsCall);
	}

	[Fact]
	public void ReadsExactNumbersWithoutCoercingIntegers()
	{
		var values = ReportExpression.Parse("F(0, -9223372036854775808, 9223372036854775807, -12.30, 0.0000000000000000000000000001)").Arguments;
		Assert.Equal(0L, values[0].Value);
		Assert.Equal(long.MinValue, values[1].Value);
		Assert.Equal(long.MaxValue, values[2].Value);
		Assert.Equal(-12.30m, values[3].Value);
		Assert.Equal(2, Assert.IsType<decimal>(values[3].Value).Scale);
		Assert.Equal(0.0000000000000000000000000001m, values[4].Value);
	}

	[Fact]
	public void DecodesJsonEscapesAndRetainsSourceOffsets()
	{
		const string TEXT = """Concat("", "销售😀", "\"\\\/\b\f\n\r\t\u0000\uD83D\uDE00", Globals.ReportName)""";
		var values = ReportExpression.Parse(TEXT).Arguments;
		Assert.Equal("", values[0].Value);
		Assert.Equal("销售😀", values[1].Value);
		Assert.Equal("\"\\/\b\f\n\r\t\0😀", values[2].Value);
		Assert.Equal(TEXT.IndexOf("Globals", StringComparison.Ordinal), values[3].Offset);
	}
	#endregion

	#region 非法输入
	[Theory]
	[InlineData(null, 0)]
	[InlineData("", 0)]
	[InlineData("  ", 2)]
	[InlineData("A.", 2)]
	[InlineData(".A", 0)]
	[InlineData("A..B", 2)]
	[InlineData("A.1B", 2)]
	[InlineData("A .B", 2)]
	[InlineData("true()", 4)]
	[InlineData("F(,1)", 2)]
	[InlineData("F(1,)", 4)]
	[InlineData("F(1 2)", 4)]
	[InlineData("F(G(1)", 6)]
	[InlineData("F()()", 3)]
	[InlineData("F() .x", 4)]
	[InlineData("F(1)\0", 4)]
	[InlineData("1 + 2", 2)]
	[InlineData("1-2", 1)]
	[InlineData("(1)", 0)]
	[InlineData("a = b", 2)]
	[InlineData("x => x", 2)]
	[InlineData("a; b", 1)]
	[InlineData("a[1]", 1)]
	[InlineData("/*...*/1", 0)]
	[InlineData("'x'", 0)]
	[InlineData("\"x", 2)]
	[InlineData("\"\\", 2)]
	[InlineData("\"a\nb\"", 2)]
	[InlineData("\"\\x\"", 2)]
	[InlineData("\"\\u01Z3\"", 5)]
	[InlineData("\"\\u123\"", 6)]
	[InlineData("\"\\uD800\"", 1)]
	[InlineData("\"\\uDC00\"", 1)]
	[InlineData("+1", 0)]
	[InlineData("01", 1)]
	[InlineData("- 1", 1)]
	[InlineData("1.", 2)]
	[InlineData("1e5", 1)]
	[InlineData("1.00000000000000000000000000001", 0)]
	[InlineData("7922816251426433759354395033.6", 0)]
	[InlineData("9223372036854775808", 0)]
	[InlineData("-9223372036854775809", 0)]
	public void RejectsInvalidTextAtTheSourcePosition(string? text, int offset) => Invalid(text!, offset);

	private static void Invalid(string text, int offset)
	{
		var error = Assert.Throws<FormatException>(() => ReportExpression.Parse(text));
		Assert.Equal(offset, error.Data["Offset"]);
	}
	#endregion

	#region 配额
	[Fact]
	public void LimitsOriginalTextAndIndividualNames()
	{
		var name = new string('x', 64);
		Assert.Equal(name, ReportExpression.Parse(name.PadLeft(4096)).Name);
		Invalid(name.PadLeft(4097), 4096);
		Invalid("Fields." + name + 'x', 71);
	}

	[Fact]
	public void LimitsDepthIncludingTheRootAndTheLeaf()
	{
		var text = string.Concat(Enumerable.Repeat("F(", 31)) + "0" + new string(')', 31);
		Assert.True(ReportExpression.Parse(text).IsCall);
		Invalid("F(" + text + ")", 64);
	}

	[Fact]
	public void LimitsTotalNodesAcrossSiblings()
	{
		var items = string.Join(',', Enumerable.Repeat("1", 255));
		Assert.Equal(255, ReportExpression.Parse($"F({items})").Arguments.Length);
		Invalid($"F({items},2)", 512);
	}
	#endregion
}
