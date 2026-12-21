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

using Zongsoft.Reporting.Definitions;

using Reader = Zongsoft.Reporting.Definitions.ReportDefinitionReader;
using Writer = Zongsoft.Reporting.Definitions.ReportDefinitionWriter;
using Format = Zongsoft.Reporting.Definitions.ReportDefinitionFormat;
using static Zongsoft.Reporting.Tests.Definitions.DefinitionFileTests;

namespace Zongsoft.Reporting.Tests.Definitions;

public class DefinitionStreamTests
{
	#region 流的所有权
	[Fact]
	public async Task StreamRemainsOpenAndDescriptorIsOpenedOnce()
	{
		var token = TestContext.Current.CancellationToken;
		var bytes = Encoding.UTF8.GetBytes("head" + Example("stores.rptj"));
		using var input = new ChunkStream(bytes);
		input.ReadExactly(new byte[4]);
		var result = await Reader.ReadAsync(input, token);
		Assert.True(result.Succeeded);
		Assert.True(input.CanRead);

		var descriptor = new Descriptor(bytes[4..]);
		var mismatch = await Reader.ReadAsync(descriptor, Format.Xml, token);
		Assert.Equal("FORMAT_MISMATCH", Assert.Single(mismatch.Diagnostics).Code);
		Assert.Same(Format.Json, mismatch.Format);
		Assert.Equal(1, descriptor.Opens);
		Assert.False(descriptor.Stream.CanRead);

		using var output = new MemoryStream();
		output.WriteByte(42);
		var written = await Writer.WriteAsync(output, result.Definition, Format.Xml, token);
		Assert.True(output.CanWrite);
		Assert.Equal(written.BytesWritten + 1, output.Position);
		Assert.Equal(42, output.ToArray()[0]);
	}

	[Theory]
	[InlineData("rptj", 19, 60)]
	[InlineData("rptx", 14, 44)]
	public async Task ConcurrentReadsReleaseFileAndPreserveLocations(string extension, int line, int column)
	{
		var token = TestContext.Current.CancellationToken;
		var file = Path.GetTempFileName();

		try
		{
			await File.WriteAllTextAsync(file, Example("stores." + extension), token);
			var descriptor = new FileReportDescriptor(file);
			var reads = Enumerable.Range(0, 16).Select(_ => Reader.ReadAsync(descriptor, token).AsTask());
			var results = await Task.WhenAll(reads);

			// 清空临时文件，确保定位只依赖各次读取已保存的信息。
			using(var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None))
				stream.SetLength(0);

			Assert.All(results, result =>
			{
				Assert.True(result.Succeeded);
				Assert.Equal("stores", result.Definition.Name);
				Assert.True(result.TryGetLocation("Datasets[0].Binding.Arguments[0].ParameterName", out var location));
				Assert.Equal((line, column), (location.LineNumber, location.ColumnNumber));
				Assert.False(location.IsApproximate);
				Assert.Equal(extension == "rptj", location.ByteOffset.HasValue);
			});
		}
		finally
		{
			File.Delete(file);
		}
	}

	[Fact]
	public async Task CancellationAndIOErrorsAreNotDefinitionDiagnostics()
	{
		using var cancelled = new CancellationTokenSource();
		cancelled.Cancel();
		var model = ReportSamples.Create().Build();
		using var target = new MemoryStream();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Reader.ReadAsync(target, cancelled.Token).AsTask());
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Writer.WriteAsync(target, model, Format.Json, cancelled.Token).AsTask());
		Assert.Equal(0, target.Length);
		using var broken = new BrokenStream();
		var token = TestContext.Current.CancellationToken;
		await Assert.ThrowsAsync<IOException>(() => Reader.ReadAsync(broken, token).AsTask());
		await Assert.ThrowsAsync<IOException>(() => Writer.WriteAsync(broken, model, Format.Json, token).AsTask());
		Assert.Equal(1, broken.Length);
	}
	#endregion

	#region 读取边界
	[Fact]
	public async Task ProbeReadsExactlyOneExtraByteAtMost()
	{
		var token = TestContext.Current.CancellationToken;
		var text = Example("stores.rptj");
		var bytes = Encoding.UTF8.GetBytes(text + new string(' ', DefinitionContract.MAXIMUM_BYTES - Encoding.UTF8.GetByteCount(text)));
		Assert.True((await Reader.ReadAsync(new MemoryStream(bytes), token)).Succeeded);
		using var input = new MemoryStream([.. bytes, 1, 2, 3]);
		var result = await Reader.ReadAsync(input, token);
		Assert.Equal("FORMAT_LIMIT", Assert.Single(result.Diagnostics).Code);
		Assert.Equal(bytes.Length + 1, input.Position);
		Assert.Equal("FORMAT_ENCODING", Assert.Single((await Reader.ReadAsync(new MemoryStream([0xFF, 0xFE, 0x00]), token)).Diagnostics).Code);
	}

	[Fact]
	public async Task DepthAppliesToSkippedContentAndDiagnosticsAreBounded()
	{
		var deep = "{\"version\":\"0.2\",\"unknown\":" + new string('[', 64) + new string(']', 64) + "}";
		Assert.Equal("FORMAT_LIMIT", Assert.Single((await Read(deep)).Diagnostics).Code);
		var invalid = Example("stores.rptj").Replace("\"sections\": [", "\"sections\": [" + string.Concat(Enumerable.Repeat("false,", 110)));
		var result = await Read(invalid);
		Assert.False(result.Succeeded);
		Assert.Equal(100, result.Diagnostics.Length);
		Assert.Equal("Sections[10]", result.Diagnostics[10].Path);
		Assert.Equal("FORMAT_INCOMPLETE", result.Diagnostics[^1].Code);
	}
	#endregion

	#region 索引与文本边界
	[Theory]
	[InlineData("json")]
	[InlineData("xml")]
	public async Task CompletedIndexSupportsConcurrentLookupsAcrossPages(string name)
	{
		Assert.True(Format.TryGet(name, out var format));
		var builder = ReportSamples.Create();

		for(int i = 0; i < DefinitionContract.MAXIMUM_ITEMS; i++)
			builder.Extensions.Add(new("urn:test", $"e{i}", 1, false, $"text{i}"));

		var file = await Write(builder.Build(), format);
		var token = TestContext.Current.CancellationToken;
		var result = await Reader.ReadAsync(new MemoryStream(file), token);
		Assert.True(result.Succeeded);
		Assert.False(result.TryGetLocation("Extensions[1024].Value", out _));

		await Parallel.ForEachAsync(Enumerable.Range(0, 1024), token, (i, _) =>
		{
			Assert.True(result.TryGetLocation($"Extensions[{i}].Value", out var location));
			Assert.Equal(format == Format.Json ? $"/extensions/{i}/value" : $"/report/extensions/extension[{i + 1}]/text()", location.Path);
			Assert.False(location.IsApproximate);

			if(location.ByteOffset.HasValue)
				Assert.True(file.AsSpan((int)location.ByteOffset.Value).StartsWith(Encoding.UTF8.GetBytes($"\"text{i}\"")));

			return ValueTask.CompletedTask;
		});
	}

	[Theory]
	[InlineData(1023)]
	[InlineData(1024)]
	[InlineData(4095)]
	[InlineData(4096)]
	public async Task XmlJoinsTextEntitiesAndSurrogatePairsAtBufferEdges(int size)
	{
		var prefix = new string('a', size);
		var content = prefix + "😀&amp;<![CDATA[<X>]]>" + prefix + "&#13;<!-- split -->\nend";
		var result = await Read(Example("stores.rptx").Replace("A&amp;B &lt;预览&gt;", content));
		Assert.True(result.Succeeded);
		Assert.Equal(prefix + "😀&<X>" + prefix + "\nend", result.Definition.Extensions[0].Value);
	}

	[Fact]
	public async Task XmlAppliesTheLimitAfterNormalizationAndRecoversAtTheNextSibling()
	{
		var file = Example("stores.rptx").Replace("</extension>", """
			</extension><extension namespace="urn:test" name="next" revision="1" required="false">next</extension>
			""");
		const string ORIGINAL = "A&amp;B &lt;预览&gt;";
		const int LIMIT = DefinitionUtility.MAXIMUM_TEXT_LENGTH;
		var normalized = await Read(file.Replace(ORIGINAL, new string('a', LIMIT - 1) + "&#13;<!-- split -->\n"));
		Assert.True(normalized.Succeeded);
		Assert.Equal(LIMIT, normalized.Definition.Extensions[0].Value.Length);

		foreach(int size in new[] { LIMIT + 1, LIMIT * 2 + 100 })
		{
			var result = await Read(file.Replace(ORIGINAL, new string('x', size)));
			var error = Assert.Single(result.Diagnostics);
			Assert.Equal("FORMAT_LIMIT", error.Code);
			Assert.Equal("Extensions[0].Value", error.Path);
			Assert.True(result.TryGetLocation("Extensions[1].Value", out var sibling));
			Assert.EndsWith("/extension[2]/text()", sibling.Path);
		}
	}
	#endregion

	#region 写出边界
	[Fact]
	public async Task ConcurrentReadsAndWritesHaveIndependentState()
	{
		var source = await Read(Example("stores.rptj"));
		Assert.True(source.Succeeded);
		var json = await Write(source.Definition, Format.Json);
		var xml = await Write(source.Definition, Format.Xml);
		var token = TestContext.Current.CancellationToken;

		await Parallel.ForEachAsync(Enumerable.Range(0, 24), token, async (index, cancellation) =>
		{
			var format = index % 2 == 0 ? Format.Json : Format.Xml;
			var bytes = await Write(source.Definition, format);
			Assert.Equal(format == Format.Json ? json : xml, bytes);
			var copy = await Reader.ReadAsync(new MemoryStream(bytes), cancellation);
			Assert.True(copy.Succeeded);
			Assert.True(copy.TryGetLocation("ReportHeader.Items[0].Name", out var location));
			Assert.Equal(format == Format.Json, location.ByteOffset.HasValue);
		});
	}

	[Fact]
	public async Task InvalidModelCharacterAndCollectionOverflowLeaveNoBytes()
	{
		var builder = ReportSamples.Create();
		builder.Title = "bad\u0001";
		using var target = new MemoryStream();
		var token = TestContext.Current.CancellationToken;
		var invalid = await Writer.WriteAsync(target, builder.Build(), Format.Json, token);
		Assert.Equal("FORMAT_CHARACTER", Assert.Single(invalid.Diagnostics).Code);
		Assert.Equal(0, target.Length);
		builder.Title = "ok";

		for(int i = 0; i < DefinitionContract.MAXIMUM_ITEMS; i++)
			builder.Extensions.Add(new("urn:test", $"e{i}", 1, false, ""));

		var file = Encoding.UTF8.GetString(await Write(builder.Build(), Format.Xml));
		Assert.True((await Read(file)).Succeeded);
		var tooMany = await Read(file.Replace("</extensions>", "<extension/></extensions>"));
		Assert.Equal("FORMAT_LIMIT", Assert.Single(tooMany.Diagnostics).Code);
		builder.Extensions.Add(new("urn:test", "extra", 1, false, ""));
		var overflow = await Writer.WriteAsync(target, builder.Build(), Format.Xml, token);
		Assert.Equal("FORMAT_LIMIT", Assert.Single(overflow.Diagnostics).Code);
		Assert.Equal(0, target.Length);
	}

	[Theory]
	[InlineData("json")]
	[InlineData(".rptx")]
	public async Task EscapingAndSurrogatePairsAcrossPageBoundaries(string name)
	{
		Assert.True(Format.TryGet(name, out var format));
		var value = new string('a', 1023) + "😀" + new string('&', 50000) + "\r\nend";
		var builder = ReportSamples.Create();
		builder.Extensions.Add(new("urn:test", "payload", 1, false, value));
		var bytes = await Write(builder.Build(), format);
		var result = await Reader.ReadAsync(new MemoryStream(bytes), TestContext.Current.CancellationToken);
		Assert.True(result.Succeeded);
		Assert.Equal(value.ReplaceLineEndings("\n"), result.Definition.Extensions[0].Value);
		Assert.Equal(bytes, await Write(result.Definition, format));
	}

	[Theory]
	[InlineData(".rptj")]
	[InlineData("XML")]
	public async Task OutputBudgetIncludesEscapingAndFinalNewline(string name)
	{
		Assert.True(Format.TryGet(name, out var format));
		var builder = ReportSamples.Create();

		for(int i = 0; i < 16; i++)
			builder.Extensions.Add(new("urn:test", $"item{i}", 1, false, "a"));

		int available = DefinitionContract.MAXIMUM_BYTES + builder.Extensions.Count - (await Write(builder.Build(), format)).Length;
		int share = available / 16;

		for(int i = 0; i < 16; i++)
		{
			int count = share + (i < available % 16 ? 1 : 0);
			builder.Extensions[i] = new("urn:test", $"item{i}", 1, false, new string('a', count));
		}

		var bytes = await Write(builder.Build(), format);
		Assert.Equal(DefinitionContract.MAXIMUM_BYTES, bytes.Length);
		var last = builder.Extensions[^1];
		builder.Extensions[^1] = new("urn:test", last.Name, 1, false, last.Value + "a");
		using var target = new MemoryStream();
		target.WriteByte(42);
		var result = await Writer.WriteAsync(target, builder.Build(), format, TestContext.Current.CancellationToken);
		Assert.False(result.Succeeded);
		Assert.Equal("FORMAT_LIMIT", Assert.Single(result.Diagnostics).Code);
		Assert.Equal(0, result.BytesWritten);
		Assert.Equal(1, target.Length);
	}
	#endregion

	#region 嵌套类型
	private sealed class ChunkStream(byte[] bytes) : MemoryStream(bytes)
	{
		public override bool CanSeek => false;
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
			base.ReadAsync(buffer[..Math.Min(7, buffer.Length)], cancellationToken);
	}

	private sealed class Descriptor(byte[] bytes) : IReportDescriptor
	{
		public string Key => "sample";
		public string Name => "wrong.rptx";
		public string Type => "application/xml";
		public string? Url => null;
		public int Opens { get; private set; }
		public MemoryStream Stream { get; } = new(bytes);

		public ValueTask<Stream> OpenAsync(CancellationToken cancellation = default)
		{
			this.Opens++;
			return ValueTask.FromResult<Stream>(this.Stream);
		}
	}

	private sealed class BrokenStream : MemoryStream
	{
		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException();
		public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
		{
			this.WriteByte(buffer.Span[0]);
			throw new IOException();
		}
	}
	#endregion
}
