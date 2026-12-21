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

#:project ../../core/src/Zongsoft.Reporting.csproj

using System.Text;
using System.Diagnostics;

using Zongsoft.Reporting.Definitions;

// 在仓库根目录运行，避免把样例准备、输出流扩容或首次 JIT 成本计入单次操作。
var snapshot = Load("snapshotView");
var stores = Load("stores");
Measure("snapshot", snapshot, 250);
Measure("stores", stores, 250);

var builder = snapshot.ToBuilder();
builder.Extensions.Add(new("urn:example", "payload", 1, false, new string('x', 65536)));
Measure("long", builder.Build(), 50);

builder.Extensions.Clear();

for(int i = 0; i < 1024; i++)
	builder.Extensions.Add(new("urn:example", $"v{i}", 1, false, "ok"));

Measure("many", builder.Build(), 20);
MeasureFailure("rptj", "\"revision\": 3", "\"revision\": 0");
MeasureFailure("rptx", "revision=\"3\"", "revision=\"0\"");

static void MeasureFailure(string extension, string original, string replacement)
{
	var file = File.ReadAllText($"core/test/Definitions/Examples/stores.{extension}").ReplaceLineEndings("\n");
	using var stream = new MemoryStream(Encoding.UTF8.GetBytes(file.Replace(original, replacement)));
	var read = Run(() =>
	{
		stream.Position = 0;
		var result = Complete(ReportDefinitionReader.ReadAsync(stream));

		if(result.Succeeded || result.Diagnostics.Length != 1 || result.Diagnostics[0].Code != ReportDiagnostic.Codes.Format.Range)
			throw new InvalidDataException();
	}, 250);

	Console.WriteLine($"invalid    {extension,-5} {stream.Length,7} B   read {read}");
}

static ReportDefinition Load(string name)
{
	using var input = File.OpenRead($"core/test/Definitions/Examples/{name}.rptj");
	var result = ReportDefinitionReader.ReadAsync(input).AsTask().GetAwaiter().GetResult();
	return result.Definition ?? throw new InvalidDataException(string.Join(Environment.NewLine, result.Diagnostics));
}

static void Measure(string sample, ReportDefinition definition, int iterations)
{
	foreach(var format in new[] { ReportDefinitionFormat.Json, ReportDefinitionFormat.Xml })
	{
		using var input = new MemoryStream();
		Write(input);
		var result = Read();
		var path = definition.Extensions.Length > 1 ? "Extensions[1023].Value" : "Sections[0].Body.Items[0].Name";
		var read = Run(() => Read(), iterations);
		var write = Run(() => Write(Stream.Null), iterations);
		var locate = Run(Locate, 5000);
		Console.WriteLine($"{sample,-10} {format.Name,-5} {input.Length,7} B   read {read}   write {write}   locate {locate}");

		ReportDefinitionReader.Result Read()
		{
			input.Position = 0;
			var value = Complete(ReportDefinitionReader.ReadAsync(input));
			return value.Succeeded ? value : throw new InvalidDataException();
		}

		void Write(Stream output)
		{
			if(!Complete(ReportDefinitionWriter.WriteAsync(output, definition, format)).Succeeded)
				throw new InvalidDataException();
		}

		void Locate()
		{
			if(!result.TryGetLocation(path, out _))
				throw new InvalidDataException(path);
		}
	}
}

// 如果发生异步挂起，当前线程的分配计数就不再适用于这次测量。
static T Complete<T>(ValueTask<T> task) => task.IsCompletedSuccessfully ? task.Result : throw new InvalidOperationException();

static string Run(Action action, int count)
{
	for(int i = 0; i < Math.Min(32, count); i++)
		action();

	var bytes = new long[5];
	var times = new double[5];

	for(int round = 0; round < bytes.Length; round++)
	{
		long started = Stopwatch.GetTimestamp();
		long allocated = GC.GetAllocatedBytesForCurrentThread();

		for(int i = 0; i < count; i++)
			action();

		bytes[round] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / count;
		times[round] = Stopwatch.GetElapsedTime(started).TotalMicroseconds / count;
	}

	Array.Sort(bytes);
	Array.Sort(times);
	return $"{bytes[2]} B/{times[2]:F2} us";
}
