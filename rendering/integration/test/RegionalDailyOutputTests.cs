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
using System.Xml.Linq;
using System.Security.Cryptography;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Rendering.Csv;
using Zongsoft.Reporting.Rendering.Html;
using Zongsoft.Reporting.Rendering.Layout;
using Zongsoft.Reporting.Runtime.Snapshots;
using Zongsoft.Reporting.Storages.Snapshots;

namespace Zongsoft.Reporting.Rendering.Integration.Tests;

public class RegionalDailyOutputTests : IDisposable
{
	#region 私有变量
	private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("regional-daily-output-");
	#endregion

	#region 端到端验收
	[Theory]
	[InlineData(false, "0D37807A01DB854269574D0B55D6E1CE314628DB1A92EBD2E29731AB3AE0BB04", "257BDA9D9C994D792D7CEB0A25E18DE24C5BAC529F877F070E167DCC6FCCCF6A")]
	[InlineData(true, "DE4D123374FA921BBC903A9598A7D1ABCCBFB451AF9BBEA363050FC187AB74E2", "3F40CC2BD17C7132B1CE9AC56970E23534A20835AC10080CC83E3B9EA0EA2BE2")]
	public async Task RendersIdenticalPagesAndRecordsAfterDisconnectingBothSources(bool empty, string htmlDigest, string csvDigest)
	{
		var token = TestContext.Current.CancellationToken;
		byte[]? html = null;
		byte[]? csv = null;

		foreach(var extension in new[] { "rptj", "rptx" })
		{
			await using var file = typeof(RegionalDailyOutputTests).Assembly.GetManifestResourceStream("regionalDaily." + extension)!;
			var source = await ReportDefinitionReader.ReadAsync(file, token);
			Assert.True(source.Succeeded, string.Join(Environment.NewLine, source.Diagnostics));
			var compiled = ReportCompiler.Compile(source.Definition, new(functions: [ReportCompiler.Dependencies.Function.Compare]), token);
			Assert.True(compiled.Succeeded, string.Join(Environment.NewLine, compiled.Diagnostics));

			foreach(bool persist in new[] { false, true })
			{
				var output = await this.RunAsync(compiled.Plan, persist, empty, token);
				html ??= output.Html;
				csv ??= output.Csv;
				Assert.Equal(html, output.Html);
				Assert.Equal(csv, output.Csv);
			}
		}

		Assert.NotNull(html);
		Assert.NotNull(csv);
		CheckPage(Encoding.UTF8.GetString(html), empty);
		const string HEADER = "unit,actualValue,targetValue,variance\r\n";
		const string ROWS = "东,100,95,5\r\n北,0,0,0\r\n南,,10,\r\n西,20,,\r\n";
		Assert.Equal(empty ? HEADER : HEADER + ROWS, Encoding.UTF8.GetString(csv));
		Assert.Equal(htmlDigest, Convert.ToHexString(SHA256.HashData(html)));
		Assert.Equal(csvDigest, Convert.ToHexString(SHA256.HashData(csv)));
	}

	private async Task<(byte[] Html, byte[] Csv)> RunAsync(ReportPlan plan, bool persist, bool empty, CancellationToken cancellation)
	{
		var definition = plan.Definition;
		var sources = new Dictionary<string, RecordBatch>(StringComparer.Ordinal)
		{
			["actualRows"] = new(definition.Datasets["actual"].Schema, empty ? [] : [["西", 20m], ["东", 40m], ["北", 0m], ["东", 60m]]),
			["targetRows"] = new(definition.Datasets["target"].Schema, empty ? [] : [[30m, "东"], [10m, "南"], [65m, "东"], [0m, "北"]]),
		};

		var input = new ReportExecutor.Input([Slot("actualRows"), Slot("targetRows")])
		{
			Limits = new() { BatchRows = 1, MaxGroups = 4, MaxTotalRows = 12 },
		};

		var key = new ISnapshotStore.Key(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid());
		await using var result = persist ?
			await ReportExecutor.ExecuteAsync(plan, input, new FileSnapshotStore(_home.FullName), key, definition.Name, 1, cancellation) :
			await ReportExecutor.ExecuteAsync(plan, input, cancellation);

		// 两个供数工厂各只允许打开一次。此时只能从执行结果回读。
		Assert.Empty(sources);
		Assert.Equal(persist, result.Snapshot != null);
		var manifest = new SnapshotManifest(key.WorkspaceId, key.RunId, key.SnapshotId, definition.Name, 1, result.Results);

		if(persist)
		{
			Assert.NotNull(result.Snapshot);
			Assert.Equal(manifest, result.Snapshot);
			manifest = result.Snapshot;
		}

		Assert.Equal(["actual", "target", "comparison"], manifest.Results.Select(item => item.Name));
		Assert.All(manifest.Results, item => Assert.Equal(empty ? 0L : 4L, item.RowCount));
		Assert.Equal("预算缺口", manifest.Results[2].Schema.Fields[3].Label);
		var parameters = ParameterValues.Bind(definition.Parameters, input.Parameters);
		var layout = new ReportLayout(plan, parameters, DateTimeOffset.UnixEpoch);
		var records = CsvExporter.Create("comparison");
		var html = await RenderAsync(result, manifest, HtmlProvider.Output, layout, cancellation);
		var csv = await RenderAsync(result, manifest, records, null, cancellation);

		// 使用不同的租约调换输出次序，复核游标已独立归位。
		Assert.Equal(csv, await RenderAsync(result, manifest, records, null, cancellation));
		Assert.Equal(html, await RenderAsync(result, manifest, HtmlProvider.Output, layout, cancellation));
		return (html, csv);

		ReportExecutor.Input.Slot Slot(string name) =>
			ReportExecutor.Input.Slot.FromReader(name, sources[name].Schema, (limits, token) =>
			{
				token.ThrowIfCancellationRequested();
				Assert.True(sources.Remove(name, out var batch));
				return ValueTask.FromResult(DatasetReader.FromRows(batch.Schema, limits, _ => batch.Rows, static row => row));
			});
	}
	#endregion

	#region 输出与核对
	private static async Task<byte[]> RenderAsync(ReportExecutor.Result result, SnapshotManifest manifest, ReportOutput output,
		ReportLayout? layout, CancellationToken cancellation)
	{
		var request = new RenderRequest(manifest.WorkspaceId, manifest.RunId, Guid.NewGuid(), manifest.SnapshotId,
			manifest.ReportId, manifest.Revision, output.Format, 1);
		var lease = new OutputLease(Guid.NewGuid(), request, DateTimeOffset.MaxValue);
		int checks = 0;
		int reads = 0;
		var input = new RenderInput(manifest, lease.Id, token =>
		{
			token.ThrowIfCancellationRequested();
			checks++;
			return ValueTask.FromResult<OutputLease?>(lease);
		}, (name, token) =>
		{
			Assert.Equal(1, checks);
			Assert.Equal("comparison", name);
			reads++;
			return result.ReadAsync(name, token);
		});

		using var destination = new MemoryStream();
		await ReportRenderer.RenderAsync(request, input, output, destination, layout == null ? null : layout.PaginateAsync, cancellation);
		Assert.Equal(2, checks);
		Assert.Equal(1, reads);
		Assert.True(destination.CanWrite);
		return destination.ToArray();
	}

	private static void CheckPage(string html, bool empty)
	{
		Assert.Contains("data-page-count=\"1\"", html);
		int start = html.IndexOf("<main>", StringComparison.Ordinal);
		int end = html.IndexOf("</main>", StringComparison.Ordinal);
		var main = XElement.Parse(html[start..(end + "</main>".Length)]);
		var page = Assert.Single(main.Elements("section"));
		Assert.Equal("1", (string?)page.Attribute("data-page"));
		Assert.Equal("区域日报（差额 = 实际 − 目标）", Assert.Single(page.Elements("div"), item => (string?)item.Attribute("data-component") == "heading").Value);
		Assert.Equal(["区域", "实际", "目标", "差额"], Cells("TableHeader"));

		if(empty)
		{
			Assert.Empty(Cells("TableCell"));
			Assert.Equal(["", "", "", ""], Cells("TableTotal"));
		}
		else
		{
			Assert.Equal(["东", "100", "95", "5", "北", "0", "0", "0", "南", "", "10", "", "西", "20", "", ""], Cells("TableCell"));
			Assert.Equal(["", "120", "105", ""], Cells("TableTotal"));
		}

		IEnumerable<string> Cells(string kind) => page.Elements("div")
			.Where(item => (string?)item.Attribute("data-component") == "rows" && (string?)item.Attribute("data-kind") == kind)
			.Select(item => item.Value);
	}
	#endregion

	#region 资源释放
	public void Dispose() => _home.Delete(true);
	#endregion
}
