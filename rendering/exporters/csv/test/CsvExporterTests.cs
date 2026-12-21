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
using System.Globalization;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Rendering.Csv;

namespace Zongsoft.Reporting.Rendering.Csv.Tests;

public class CsvExporterTests
{
	#region 静态变量
	private static readonly ResultSchema _schema = new([new("value", "值", FieldType.String, true, FieldRole.Detail)]);
	#endregion

	#region 格式与重读
	[Fact]
	public async Task ReadsTheNamedResultAndPreservesScalarValuesAcrossCultures()
	{
		var token = TestContext.Current.CancellationToken;
		var schema = new ResultSchema([
			new("name", "名称", FieldType.String, true, FieldRole.Dimension),
			new("code", "代码", FieldType.String, true, FieldRole.Detail),
			new("count", "笔数", FieldType.Int64, true, FieldRole.Measure),
			new("amount", "金额", FieldType.Decimal, true, FieldRole.Measure, 18, 2),
			new("active", "有效", FieldType.Boolean, true, FieldRole.Detail),
			new("day", "日期", FieldType.Date, true, FieldRole.Detail),
			new("at", "时间", FieldType.Instant, true, FieldRole.Detail),
		]);

		var date = new DateOnly(2026, 12, 18);
		var instant = new DateTimeOffset(2026, 12, 18, 8, 10, 25, TimeSpan.FromHours(8)).AddTicks(7);
		var first = new RecordBatch(schema, [["东,\"一区\"\r\n续行", "0012", -1L, -1234.50m, true, date, instant]]);
		var second = new RecordBatch(schema, [["", null, null, null, false, null, null], ["=1+1", "+012", null, null, null, null, null]]);
		int reads = 0;
		var input = CreateInput(schema, 3, (name, cancellation) =>
		{
			Assert.Equal("detail", name);
			Assert.Equal(token, cancellation);
			reads++;
			return new[] { first, second }.ToAsyncEnumerable();
		});

		var output = CsvExporter.Create("detail");
		Assert.Equal("csv", output.Format);
		var culture = CultureInfo.CurrentCulture;

		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
			for(int i = 0; i < 2; i++)
			{
				using var destination = new MemoryStream();
				await output.WriteAsync(input, destination, token);
				Assert.True(destination.CanWrite);
				Assert.Equal("name,code,count,amount,active,day,at\r\n" +
					"\"东,\"\"一区\"\"\r\n续行\",0012,-1,-1234.50,true,2026-12-18,2026-12-18T08:10:25.0000007+08:00\r\n" +
					"\"\",,,,false,,\r\n=1+1,+012,,,,,\r\n", Encoding.UTF8.GetString(destination.ToArray()));
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = culture;
		}

		Assert.Equal(2, reads);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task EmptyResultsGetTheirHeaderFromTheManifest(bool explicitBatch)
	{
		var input = CreateInput(_schema, 0, (_, _) => explicitBatch ?
			new[] { new RecordBatch(_schema, []) }.ToAsyncEnumerable() : AsyncEnumerable.Empty<RecordBatch>());
		using var destination = new MemoryStream();
		await CsvExporter.Create("detail").WriteAsync(input, destination, TestContext.Current.CancellationToken);
		Assert.Equal("value\r\n", Encoding.UTF8.GetString(destination.ToArray()));
	}

	[Fact]
	public async Task LargeTextCrossesBuffersWithoutSplittingUnicodeOrQuotes()
	{
		var text = new string('x', 8183) + "🌏\"" + new string('中', 6000) + "\"";
		var input = CreateInput(_schema, 1, (_, _) => new[] { new RecordBatch(_schema, [[text]]) }.ToAsyncEnumerable());
		using var destination = new Destination();
		await CsvExporter.Create("detail").WriteAsync(input, destination, TestContext.Current.CancellationToken);
		Assert.True(destination.Writes > 1);
		Assert.Equal("value\r\n\"" + text.Replace("\"", "\"\"") + "\"\r\n", Encoding.UTF8.GetString(destination.ToArray()));
	}
	#endregion

	#region 失败与取消
	[Fact]
	public async Task UnknownResultCannotOpenAnySource()
	{
		var input = CreateInput(_schema, 0, (_, _) => throw new InvalidOperationException());
		using var destination = new MemoryStream();
		await Assert.ThrowsAsync<KeyNotFoundException>(() =>
			CsvExporter.Create("Detail").WriteAsync(input, destination, TestContext.Current.CancellationToken).AsTask());
		Assert.Equal(0, destination.Length);
	}

	[Theory]
	[InlineData(0, false)]
	[InlineData(2, false)]
	[InlineData(1, true)]
	public async Task RejectsChangesInSchemaOrRowCount(int count, bool changed)
	{
		var schema = changed ? new ResultSchema([new("value", "变化", FieldType.String, true, FieldRole.Detail)]) : _schema;
		var input = CreateInput(_schema, count, (_, _) => new[] { new RecordBatch(schema, [["A"]]) }.ToAsyncEnumerable());
		using var destination = new MemoryStream();
		await Assert.ThrowsAsync<InvalidDataException>(() =>
			CsvExporter.Create("detail").WriteAsync(input, destination, TestContext.Current.CancellationToken).AsTask());
		Assert.True(destination.CanWrite);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LateReadFailureAndWriteCancellationBothReleaseTheReader(bool cancel)
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		int closed = 0;
		var input = CreateInput(_schema, 1, (_, _) => ReadAsync());
		using var destination = new Destination(cancel ? stop : null);
		var task = CsvExporter.Create("detail").WriteAsync(input, destination, stop.Token).AsTask();

		if(cancel)
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
		else
			await Assert.ThrowsAsync<IOException>(() => task);

		Assert.True(destination.CanWrite);
		Assert.Equal(1, destination.Writes);
		Assert.Equal(1, closed);
		Assert.Equal("value\r\nA\r\n", Encoding.UTF8.GetString(destination.ToArray()));

		async IAsyncEnumerable<RecordBatch> ReadAsync()
		{
			try
			{
				await Task.Yield();
				yield return new RecordBatch(_schema, [["A"]]);
				throw new IOException();
			}
			finally
			{
				closed++;
			}
		}
	}
	#endregion

	#region 辅助方法
	private static RenderInput CreateInput(ResultSchema schema, long count, Func<string, CancellationToken, IAsyncEnumerable<RecordBatch>> read)
	{
		var snapshot = new SnapshotManifest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "daily", 1,
			[new("other", _schema, 0), new("detail", schema, count)]);
		return new(snapshot, Guid.NewGuid(), _ => throw new InvalidOperationException(), read);
	}
	#endregion

	#region 嵌套类型
	private sealed class Destination(CancellationTokenSource? stop = null) : MemoryStream
	{
		internal int Writes { get; private set; }

		public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
		{
			this.Writes++;
			await base.WriteAsync(buffer, cancellationToken);

			if(stop != null)
				await stop.CancelAsync();
		}
	}
	#endregion
}
