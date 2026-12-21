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
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Rendering.Layout;

namespace Zongsoft.Reporting.Rendering.Tests;

public class ReportLayoutTests
{
	#region 测试样本
	private static readonly ResultSchema _schema = new([
		new("unit", "区域", FieldType.String, false, FieldRole.Dimension),
		new("amount", "金额", FieldType.Decimal, true, FieldRole.Measure, 18, 2),
	]);

	private static ReportDefinition.Builder Daily(bool repeat = true, bool totals = true)
	{
		var builder = ReportDefinition.CreateBuilder("sample", "日报", "en-US", ReportDefinition.CurrentVersion);
		builder.Datasets.Add(new("unused", new DatasetBinding.Supplied("privateRows"), _schema));
		builder.Datasets.Add(new("sales", new DatasetBinding.Supplied("salesRows"), _schema));
		builder.ReportHeader = new(5000, [new ComponentDefinition.TextBox("title", new(0, 0, 50000, 5000),
			new ReportValue<string>.Formula("fx-v1", "Globals.ReportTitle"))]);
		builder.ReportFooter = new(5000, [new ComponentDefinition.Card("sum", new(0, 0, 50000, 5000),
			"sales", "amount", AggregateFunction.Sum, "Total", new(format: new ReportValue<string>.Literal("F2")))]);

		var page = new ReportDefinition.Section.PageSettings(60000, 40000, 5000, 5000, 5000, 5000);
		var header = new ComponentDefinition.TextBox("heading", new(0, 0, 50000, 5000), new ReportValue<string>.Literal("销售"));
		var footer = new ComponentDefinition.TextBox("number", new(0, 0, 50000, 5000),
			new ReportValue<string>.Formula("fx-v1", """Concat(Globals.PageNumber, "/", Globals.TotalPages)"""));
		var format = new ReportValue<string>.Formula("fx-v1", """If(GreaterThan(Fields.amount, 1), "F2", "F1")""");
		var table = new ComponentDefinition.Table("detail", new(0, 0, 50000, 20000), "sales", [
			new("unit", "区域", 20000),
			new("amount", "金额", 30000, totals ? AggregateFunction.Sum : null, new(alignment: ComponentDefinition.Alignment.Right, format: format)),
		], repeat, style: new(fontSize: 4000, color: "#123456", format: new ReportValue<string>.Literal("F2")));

		builder.Sections.Add(new("main", page, new(20000, [table]), new(5000, [header]), new(5000, [footer])));
		return builder;
	}

	private static ReportLayout Layout(ReportDefinition.Builder builder, ReportLayout.Limits? limits = null)
	{
		var definition = builder.Build();
		var result = ReportCompiler.Compile(definition, cancellation: TestContext.Current.CancellationToken);
		Assert.True(result.Succeeded);
		var parameters = ParameterValues.Bind(definition.Parameters, new Dictionary<string, object?>());
		return new ReportLayout(result.Plan, parameters, DateTimeOffset.UnixEpoch, limits);
	}

	private static RenderInput Input(long count, params RecordBatch[] batches)
	{
		var snapshot = new SnapshotManifest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "sample", 7, [new("sales", _schema, count)]);
		var request = new RenderRequest(snapshot.WorkspaceId, snapshot.RunId, Guid.NewGuid(), snapshot.SnapshotId, "sample", 7, "html", 1);
		var lease = new OutputLease(Guid.NewGuid(), request, DateTimeOffset.MaxValue);
		return new RenderInput(snapshot, lease.Id, _ => ValueTask.FromResult<OutputLease?>(lease), (name, token) =>
		{
			token.ThrowIfCancellationRequested();
			Assert.Equal("sales", name);
			return batches.ToAsyncEnumerable();
		});
	}

	private static RenderInput Rows(int count) => Input(count,
		new RecordBatch(_schema, [.. Enumerable.Range(1, count).Select(i => ImmutableArray.Create<object?>($"A{i}", (decimal)i))]));

	private static ReportElement.Text[] Texts(ReportPage[] pages) =>
		[.. pages.SelectMany(page => page.Elements).Cast<ReportElement.Text>()];
	#endregion

	#region 布局与分页
	[Theory]
	[InlineData(0, true, 1)]
	[InlineData(1, false, 1)]
	[InlineData(3, true, 2)]
	[InlineData(4, true, 3)]
	public async Task PlacesFiveBandsAndResolvesNumbersAfterPagination(int count, bool totals, int expected)
	{
		var token = TestContext.Current.CancellationToken;
		var pages = await Layout(Daily(totals: totals)).PaginateAsync(Rows(count), token).ToArrayAsync(token);

		Assert.Equal(expected, pages.Length);
		Assert.Equal("日报", Assert.Single(Texts(pages), element => element.ComponentId == "title").Value);
		Assert.Equal("sum", pages[^1].Elements[^2].ComponentId);
		Assert.Single(Texts(pages), element => element.ComponentId == "sum");

		for(int i = 0; i < pages.Length; i++)
		{
			var page = pages[i];
			Assert.Equal(i + 1, page.Number);
			Assert.Equal(60000, page.Width);
			Assert.Equal(40000, page.Height);
			var heading = Assert.Single(page.Elements, element => element.ComponentId == "heading");
			Assert.Equal((5000, 5000), (heading.Left, heading.Top));
			var number = Assert.IsType<ReportElement.Text>(Assert.Single(page.Elements, element => element.ComponentId == "number"));
			Assert.Equal(30000, number.Top);
			Assert.Equal($"{i + 1}/{expected}", number.Value);
			Assert.True(page.Elements.Length > 2);

			foreach(var item in page.Elements.Skip(1).SkipLast(1))
			{
				Assert.InRange(item.Top, 10000, 30000 - item.Height);
				Assert.InRange(item.Left, 5000, 55000 - item.Width);
			}

			foreach(var left in page.Elements)
			{
				foreach(var right in page.Elements)
				{
					if(!ReferenceEquals(left, right))
						Assert.True(left.Top + left.Height <= right.Top || right.Top + right.Height <= left.Top ||
							left.Left + left.Width <= right.Left || right.Left + right.Width <= left.Left);
				}
			}
		}

		var cells = Texts(pages).Where(element => element.Kind == ReportElement.TextKind.TableCell).ToArray();
		Assert.Equal(count * 2, cells.Length);
		Assert.Equal(Enumerable.Range(1, count).Select(i => $"A{i}"), cells.Where(cell => cell.Left == 5000).Select(cell => cell.Value));
		Assert.Equal(totals ? 2 : 0, Texts(pages).Count(element => element.Kind == ReportElement.TextKind.TableTotal));

		if(count == 3)
		{
			Assert.Equal([20000, 25000, 15000], cells.Where(cell => cell.Left == 5000).Select(cell => cell.Top));
			Assert.Equal(["1.0", "2.00", "3.00"], cells.Where(cell => cell.Left == 25000).Select(cell => cell.Value));
			Assert.Equal(ComponentDefinition.Alignment.Right, cells[1].Alignment);
			Assert.Equal("#123456", cells[1].Color);
			Assert.Equal("6.00", Texts(pages).Last(element => element.Kind == ReportElement.TextKind.TableTotal).Value);
			Assert.Equal("Total 6.00", Texts(pages).Single(element => element.ComponentId == "sum").Value);
		}
	}

	[Theory]
	[InlineData(false, 2, 2)]
	[InlineData(true, 3, 4)]
	public async Task ContinuationHonorsRepeatHeaderAndKeepsRowsWhole(bool repeat, int pageCount, int headers)
	{
		var token = TestContext.Current.CancellationToken;
		var pages = await Layout(Daily(repeat, false)).PaginateAsync(Rows(5), token).ToArrayAsync(token);
		Assert.Equal(pageCount, pages.Length);
		Assert.Equal(headers, Texts(pages).Count(element => element.Kind == ReportElement.TextKind.TableHeader));
		Assert.Equal(repeat ? 15000 : 10000, pages[1].Elements.Cast<ReportElement.Text>().First(cell => cell.Kind == ReportElement.TextKind.TableCell).Top);
	}

	[Fact]
	public async Task EmptyFileResultWithoutPartsUsesTheManifestSchema()
	{
		var token = TestContext.Current.CancellationToken;
		var layout = Layout(Daily());
		var memory = await layout.PaginateAsync(Rows(0), token).ToArrayAsync(token);
		var file = await layout.PaginateAsync(Input(0), token).ToArrayAsync(token);
		Assert.Single(file);
		Assert.Equal(Texts(memory), Texts(file));
		Assert.DoesNotContain(Texts(file), element => element.Kind == ReportElement.TextKind.TableCell);
	}

	[Fact]
	public async Task MovesWholeMultilineRowWithContinuationHeading()
	{
		var token = TestContext.Current.CancellationToken;
		var input = Input(2, new RecordBatch(_schema, [["东", 1m], ["一二三四五六", 2m]]));
		var pages = await Layout(Daily(totals: false)).PaginateAsync(input, token).ToArrayAsync(token);
		Assert.Equal(2, pages.Length);
		var lines = pages[1].Elements.Cast<ReportElement.Text>().Where(text => text.Kind == ReportElement.TextKind.TableCell).ToArray();
		Assert.Equal(2, lines.Length);
		Assert.Equal("一二三四五\n六", lines[0].Value);
		Assert.All(lines, text => Assert.Equal((15000, 10000), (text.Top, text.Height)));
		Assert.Equal("sum", pages[1].Elements[^2].ComponentId);
	}

	[Fact]
	public async Task ContentAndStyleParticipateInPhysicalTextEquality()
	{
		var token = TestContext.Current.CancellationToken;
		var pages = await Layout(Daily()).PaginateAsync(Rows(1), token).ToArrayAsync(token);
		var title = Assert.Single(Texts(pages), element => element.ComponentId == "title");
		var same = title.WithTop(title.Top);
		Assert.NotSame(title, same);
		Assert.Equal(title, same);
		Assert.Equal(title.GetHashCode(), same.GetHashCode());
		Assert.NotEqual(title, title.WithTop(0));
		Assert.NotEqual(title, new ReportElement.Text(title.ComponentId, title.Left, title.Top, title.Width, title.Height,
			title.Kind, "new", title.Font, title.FontSize, title.LineHeight));
		Assert.NotEqual(title, new ReportElement.Text(title.ComponentId, title.Left, title.Top, title.Width, title.Height,
			title.Kind, title.Value, title.Font, title.FontSize, title.LineHeight, color: "#00FF00"));
	}

	[Fact]
	public async Task WrapsWholeGraphemesAndHonorsSectionBreaksAndVisibility()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportDefinition.CreateBuilder("sample", "日报", "zh-CN", ReportDefinition.CurrentVersion);
		var first = new ComponentDefinition.TextBox("first", new(0, 0, 8000, 5000), new ReportValue<string>.Literal("汉😀A\u0301"));
		var next = new ComponentDefinition.TextBox("next", new(0, 6000, 8000, 5000), new ReportValue<string>.Literal("B"));
		var side = new ComponentDefinition.TextBox("side", new(8000, 0, 8000, 5000), new ReportValue<string>.Literal("1\r\n2"));
		var hidden = new ComponentDefinition.TextBox("hidden", first.Box, new ReportValue<string>.Literal("x"),
			visible: new ReportValue<bool>.Formula("fx-v1", "Equal(1,2)"));
		var last = new ComponentDefinition.TextBox("last", new(0, 0, 10000, 5000), new ReportValue<string>.Literal("Z"));
		builder.Sections.Add(new("first", new(16000, 16000), new(11000, [first, side, hidden, next])));
		builder.Sections.Add(new("last", new(18000, 10000), new(5000, [last])));

		var pages = await Layout(builder).PaginateAsync(Rows(0), token).ToArrayAsync(token);
		Assert.Equal(2, pages.Length);
		Assert.Equal(3, pages[0].Elements.Length);
		var text = Assert.IsType<ReportElement.Text>(pages[0].Elements[0]);
		Assert.Equal("汉😀\nA\u0301", text.Value);
		Assert.Equal(10000, text.Height);
		Assert.Equal(5000, text.LineHeight);
		Assert.Equal("1\n2", Assert.IsType<ReportElement.Text>(pages[0].Elements[1]).Value);
		Assert.Equal(11000, pages[0].Elements[2].Top);
		Assert.Equal(18000, pages[1].Width);
		Assert.Equal("last", Assert.Single(pages[1].Elements).ComponentId);
	}

	[Fact]
	public async Task KeepsNullAndZeroDistinctAcrossBatchesAndIndependentEnumerations()
	{
		var token = TestContext.Current.CancellationToken;
		var layout = Layout(Daily());
		var first = Input(2, new RecordBatch(_schema, [["南", null]]), new RecordBatch(_schema, [["北", 0m]]));
		var both = await Task.WhenAll(layout.PaginateAsync(first, token).ToArrayAsync(token).AsTask(),
			layout.PaginateAsync(Rows(2), token).ToArrayAsync(token).AsTask());

		var values = Texts(both[0]).Where(element => element.Kind == ReportElement.TextKind.TableCell).Select(cell => cell.Value);
		Assert.Equal(["南", "", "北", "0.0"], values);
		Assert.Equal("Total 0.00", Texts(both[0]).Single(element => element.Kind == ReportElement.TextKind.Card).Value);
		Assert.Equal("Total 3.00", Texts(both[1]).Single(element => element.Kind == ReportElement.TextKind.Card).Value);
	}
	#endregion

	#region 失败边界
	[Fact]
	public async Task RejectsOverflowInsideFixedBandsAndOverlappingVisibleElements()
	{
		var token = TestContext.Current.CancellationToken;
		var header = Daily();
		var title = new ComponentDefinition.TextBox("title", new(0, 0, 50000, 5000), new ReportValue<string>.Literal("A\nB"));
		header.ReportHeader = new(5000, [title]);
		await Assert.ThrowsAsync<InvalidOperationException>(() => Layout(header).PaginateAsync(Rows(0), token).FirstAsync(token).AsTask());

		var overlap = Daily();
		var other = new ComponentDefinition.TextBox("other", new(2000, 0, 10000, 5000), new ReportValue<string>.Literal("A"));
		overlap.Sections[0] = overlap.Sections[0].WithBody(new(5000, [
			new ComponentDefinition.TextBox("text", new(0, 0, 10000, 5000), new ReportValue<string>.Literal("B")), other,
		]));
		await Assert.ThrowsAsync<InvalidOperationException>(() => Layout(overlap).PaginateAsync(Rows(0), token).FirstAsync(token).AsTask());
	}

	[Fact]
	public async Task RejectsAnOversizedRowBeforeEmittingAnyPage()
	{
		var token = TestContext.Current.CancellationToken;
		var input = Input(1, new RecordBatch(_schema, [[new string('界', 16), 1m]]));
		await Assert.ThrowsAsync<InvalidOperationException>(() => Layout(Daily()).PaginateAsync(input, token).FirstAsync(token).AsTask());
	}

	[Theory]
	[InlineData("rows")]
	[InlineData("memory")]
	[InlineData("pages")]
	[InlineData("elements")]
	public async Task FailsAtTheConfiguredBudget(string budget)
	{
		var token = TestContext.Current.CancellationToken;
		var limits = budget switch
		{
			"rows" => new ReportLayout.Limits { MaxRows = 2 },
			"memory" => new ReportLayout.Limits { MaxWorkingBytes = 512 },
			"pages" => new ReportLayout.Limits { MaxPages = 1 },
			"elements" => new ReportLayout.Limits { MaxElements = 4 },
			_ => throw new InvalidOperationException(),
		};

		await Assert.ThrowsAsync<InvalidOperationException>(() => Layout(Daily(), limits).PaginateAsync(Rows(3), token).ToArrayAsync(token).AsTask());
	}

	[Fact]
	public async Task RejectsTruncationExtraDataSchemaDriftAndMissingRows()
	{
		var token = TestContext.Current.CancellationToken;
		var batch = new RecordBatch(_schema, [["东", 1m]]);
		var changed = new ResultSchema([new("x", "X", FieldType.Int64, false, FieldRole.Measure)]);
		var layout = Layout(Daily());

		foreach(var input in new[] { Input(1), Input(2, batch), Input(1, batch, batch), Input(1, new RecordBatch(changed, [[1L]])) })
			await Assert.ThrowsAsync<InvalidDataException>(() => layout.PaginateAsync(input, token).FirstAsync(token).AsTask());
	}

	[Fact]
	public async Task CancellationStopsBetweenPhysicalPages()
	{
		using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		await using var pages = Layout(Daily()).PaginateAsync(Rows(3), source.Token).GetAsyncEnumerator(source.Token);
		Assert.True(await pages.MoveNextAsync());
		source.Cancel();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pages.MoveNextAsync().AsTask());
	}
	#endregion
}
