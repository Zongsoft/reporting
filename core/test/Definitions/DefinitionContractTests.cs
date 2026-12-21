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
using Zongsoft.Reporting.Definitions;

using static Zongsoft.Reporting.Tests.Definitions.DefinitionFileTests;

namespace Zongsoft.Reporting.Tests.Definitions;

public class DefinitionContractTests
{
	#region 契约覆盖
	[Theory]
	[InlineData("json")]
	[InlineData("xml")]
	public async Task FirstReadPreservesEveryContractMember(string name)
	{
		Assert.True(ReportDefinitionFormat.TryGet(name, out var format));
		var expected = Create();
		var bytes = await Write(expected, format);
		var result = await ReportDefinitionReader.ReadAsync(new MemoryStream(bytes), format, TestContext.Current.CancellationToken);
		Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));

		// 必须从根枚举完整契约。只检查写出的成员，发现不了双向同时漏掉的可选项。
		var pending = new Dictionary<DefinitionContract.Member, string>();
		Collect(DefinitionContract.Report);
		Compare(DefinitionContract.Report, expected, result.Definition, pending);
		Assert.Empty(pending.Values);

		// 首次读回的模型值和第二次保存的字节是两个独立的断言。
		Assert.Equal(bytes, await Write(result.Definition, format));

		void Collect(DefinitionContract.Node node)
		{
			foreach(var member in node.Members)
			{
				if(pending.TryAdd(member, $"{node.Name}.{member.Name}") && member.Target != null)
					Collect(member.Target);
			}
		}
	}
	#endregion

	#region 逐项比对
	// 仅在测试中按模型路径取值，独立于 Reader.Create 与 Writer.WriteMembers。
	private static void Compare(DefinitionContract.Node node, object expected, object actual, Dictionary<DefinitionContract.Member, string> pending)
	{
		Assert.Equal(expected.GetType(), actual.GetType());

		if(node.IsChoice)
		{
			var branch = Assert.Single(node.Members, item => item.Name.Equals(expected.GetType().Name, StringComparison.OrdinalIgnoreCase));
			pending.Remove(branch);

			if(expected is ReportValue<string>.Literal literal)
				Assert.Equal(literal.Value, Assert.IsType<ReportValue<string>.Literal>(actual).Value);
			else if(expected is ReportValue<bool>.Literal visible)
				Assert.Equal(visible.Value, Assert.IsType<ReportValue<bool>.Literal>(actual).Value);
			else
				Compare(branch.Target!, expected, actual, pending);

			return;
		}

		foreach(var member in node.Members)
		{
			var before = Get(expected, member.Path);
			var after = Get(actual, member.Path);

			if(member.Target == DefinitionContract.DefaultValue)
			{
				var parameter = (ReportDefinition.Parameter)expected;
				Assert.Equal(parameter.HasDefaultValue, ((ReportDefinition.Parameter)actual).HasDefaultValue);
				Assert.Equal(before, after);

				if(parameter.HasDefaultValue)
				{
					pending.Remove(member);
					var name = before == null ? DefinitionContract.Names.IsNull : DefinitionContract.Names.Literal;
					pending.Remove(member.Target.Members[member.Target.IndexOf(name)]);
				}

				continue;
			}

			if(before == null)
			{
				Assert.Null(after);
				continue;
			}

			Assert.NotNull(after);

			if(member.Form == DefinitionContract.Form.Collection)
			{
				var left = ((IEnumerable)before).Cast<object>().ToArray();
				var right = ((IEnumerable)after).Cast<object>().ToArray();
				Assert.Equal(left.Length, right.Length);

				if(left.Length == 0)
					continue;

				for(int i = 0; i < left.Length; i++)
					Compare(member.Target!, left[i], right[i], pending);
			}
			else if(member.Target != null)
				Compare(member.Target, before, after, pending);
			else
				Assert.Equal(before, after);

			pending.Remove(member);
		}

		static object? Get(object value, string path)
		{
			object? current = value;

			foreach(var name in path.Split('.'))
			{
				Assert.NotNull(current);
				var property = current.GetType().GetProperty(name);
				Assert.NotNull(property);
				current = property.GetValue(current);
			}

			return current;
		}
	}
	#endregion

	#region 完整样例
	private static ReportDefinition Create()
	{
		var builder = ReportSamples.Create();
		builder.Sources.Add(new("orders", "MySql", "catalog/orders"));
		builder.Parameters.Add(new("missing", "未指定", FieldType.String, false, true));
		builder.Parameters.Add(new("nil", "空值", FieldType.String, false, true, null));
		builder.Parameters.Add(new("rate", "比例", FieldType.Decimal, false, false, 0.1234m));
		builder.Datasets.Add(new("view", new DatasetBinding.Query("orders", new QueryRequest.TableOrView("sales", "daily")), ReportSamples.Schema));
		builder.Datasets.Add(new("script", new DatasetBinding.Query("orders", new QueryRequest.Script("sql", "  select 1\n ")), ReportSamples.Schema));
		builder.Datasets.Add(new("actual", new DatasetBinding.Query("orders", new QueryRequest.Command("orders/daily", 2), [new("tax", "rate")]), ReportSamples.Schema));
		builder.Datasets.Add(new("target", new DatasetBinding.Shared("catalog/plan", 3, [new("ratio", "rate")]), ReportSamples.Schema));
		builder.Datasets.Add(new("offline", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Calculations.Add(ReportSamples.Compare("comparison", "actual", "target"));
		builder.Resources.Add(new("logo", "image/png", new("assets/company", 5)));
		builder.Extensions.Add(new("urn:example:layout", "theme", 2, true, "  A&B <x>  "));

		var style = new ComponentDefinition.StyleSettings("宋体", 12, "#123456", "#FEDCBA", ComponentDefinition.Alignment.Right, new ReportValue<string>.Literal("N3"));
		var format = new ComponentDefinition.StyleSettings(format: new ReportValue<string>.Formula("fx", "Parameters.pattern"));
		var visible = new ReportValue<bool>.Formula("fx", "Parameters.show");
		var hidden = new ReportValue<bool>.Literal(false);
		builder.ReportHeader = new(20, [new ComponentDefinition.Image("brand", new(0, 1, 50, 10), "logo", "标志", visible)]);
		builder.ReportFooter = new(18, [new ComponentDefinition.Card("total", new(2, 1, 96, 12), "actual", "amount", AggregateFunction.Sum, "总额", style, hidden)]);

		var body = new ReportDefinition.Band(250,
		[
			new ComponentDefinition.Table("rows", new(0, 0, 90, 115), "comparison", [new("amount", "金额", 70, AggregateFunction.Maximum, format)], true, "unit", style, visible),
			new ComponentDefinition.Chart("chart", new(3, 125, 92, 110), "actual", ComponentDefinition.ChartKind.Bar, "unit", "amount", AggregateFunction.Sum, style, hidden),
			new ComponentDefinition.Line("end", new(0, 240, 97, 1), "#2468AC", visible),
		]);
		var header = new ComponentDefinition.TextBox("heading", new(1, 2, 80, 8), new ReportValue<string>.Literal("标题"), style, visible);
		var footer = new ComponentDefinition.TextBox("page", new(2, 1, 60, 9), new ReportValue<string>.Formula("fx", "Globals.PageNumber"));
		builder.Sections[0] = new("main", new(150, 360, 11, 12, 13, 14), body, new(12, [header]), new(15, [footer]));
		return builder.Build();
	}
	#endregion
}
