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

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

// 仅比较已有行来源与读取器之间的单次绑定。所有路径复用同一份测试输入，不计迭代、投影和终点对象的构造。
// 此处的类型只代表三种引用关系，不依赖 Reporting 运行时。
var source = new Source([1, 2, 3], new EndInfo(3));
var samples = new Rows[50_000];

Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}");
Measure("override", 3, () => new Derived(source));
Measure("read", null, () => new Adapter(source.Read, null));
Measure("read + end", 3, () => new Adapter(source.Read, source.GetEndInfo));
Measure("read + end, prebound", 3, Bind(source));

static Func<Rows> Bind(Source source)
{
	Func<CancellationToken, IEnumerable<int>> read = source.Read;
	Func<EndInfo> getEndInfo = source.GetEndInfo;
	return () => new Adapter(read, getEndInfo);
}

void Measure(string name, long? expected, Func<Rows> create)
{
	for(int round = 0; round <= 3; round++)
	{
		long before = GC.GetAllocatedBytesForCurrentThread();

		for(int i = 0; i < samples.Length; i++)
			samples[i] = create();

		long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

		if(round != 0)
			Console.WriteLine($"{name,-22} {round} {bytes / (double)samples.Length:F2} B/instance");

		if(!ReferenceEquals(samples[^1].Read(default), source.Read(default)) ||
			samples[^1].GetEndInfo()?.ExpectedRows != expected)
			throw new InvalidOperationException();

		GC.KeepAlive(samples);
	}
}

file sealed class Source(int[] rows, EndInfo info)
{
	public IEnumerable<int> Read(CancellationToken cancellation) => rows;
	public EndInfo GetEndInfo() => info;
}

file sealed class EndInfo(long expectedRows)
{
	public long ExpectedRows { get; } = expectedRows;
}

file abstract class Rows
{
	public abstract IEnumerable<int> Read(CancellationToken cancellation);
	public abstract EndInfo? GetEndInfo();
}

file sealed class Derived(Source source) : Rows
{
	public override IEnumerable<int> Read(CancellationToken cancellation) => source.Read(cancellation);
	public override EndInfo GetEndInfo() => source.GetEndInfo();
}

file sealed class Adapter(Func<CancellationToken, IEnumerable<int>> read, Func<EndInfo>? getEndInfo) : Rows
{
	public override IEnumerable<int> Read(CancellationToken cancellation) => read(cancellation);
	public override EndInfo? GetEndInfo() => getEndInfo?.Invoke();
}
