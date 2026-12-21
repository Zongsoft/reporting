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

using System;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

using Zongsoft.Reporting.Data;

// 只比较从现成对象投影到最终行的分配，不含来源、外层批次数组和存储。
var schema = new ResultSchema([
	new("forumId", "Forum ID", FieldType.Int64, false, FieldRole.Dimension),
	new("groupId", "Group ID", FieldType.Int64, false, FieldRole.Dimension),
	new("name", "Name", FieldType.String, false, FieldRole.Detail),
]);
var source = new Forum(1031, 513, "Public");

Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}");
Measure("collection", static item => [(long)item.ForumId, (long)item.GroupId, item.Name]);
Measure("exact builder", static item =>
{
	var row = ImmutableArray.CreateBuilder<object?>(3);
	row.Add((long)item.ForumId);
	row.Add((long)item.GroupId);
	row.Add(item.Name);
	return row.MoveToImmutable();
});
Measure("dedicated array", static item =>
{
	object?[] row = [(long)item.ForumId, (long)item.GroupId, item.Name];
	return ImmutableCollectionsMarshal.AsImmutableArray(row);
});
Measure("fill span", static item =>
{
	var row = new object?[3];
	Fill(item, row);
	return ImmutableCollectionsMarshal.AsImmutableArray(row);
});
Measure("copy array", static item =>
{
	object?[] row = [(long)item.ForumId, (long)item.GroupId, item.Name];
	return ImmutableArray.CreateRange(row);
});

Func<Forum, object?>[] narrow = [static row => row.ForumId, static row => row.GroupId, static row => row.Name];
Func<Forum, object?>[] wide = [static row => (long)row.ForumId, static row => (long)row.GroupId, static row => row.Name];
Measure("widen after getter", item => [(long)(ushort)narrow[0](item)!, (long)(ushort)narrow[1](item)!, narrow[2](item)]);
Measure("widen in getter", item => [wide[0](item), wide[1](item), wide[2](item)]);

void Measure(string name, Func<Forum, ImmutableArray<object?>> project)
{
	var batch = new RecordBatch(schema, [project(source)]);
	if(batch.Rows[0][0] is not 1031L || batch.Rows[0][1] is not 513L || !Equals(batch.Rows[0][2], source.Name))
		throw new InvalidOperationException(name);

	const int COUNT = 100_000;
	var samples = new long[3];
	var rows = new ImmutableArray<object?>[COUNT];

	for(int round = -1; round < samples.Length; round++)
	{
		var before = GC.GetAllocatedBytesForCurrentThread();
		for(int i = 0; i < rows.Length; i++)
			rows[i] = project(source);
		var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		if(round >= 0)
			samples[round] = bytes / COUNT;
		Array.Clear(rows);
	}

	Console.WriteLine($"{name,-22} {string.Join(", ", samples)} B/row");
}

static void Fill(Forum item, Span<object?> row)
{
	row[0] = (long)item.ForumId;
	row[1] = (long)item.GroupId;
	row[2] = item.Name;
}

internal sealed class Forum(ushort forumId, ushort groupId, string name)
{
	public ushort ForumId { get; } = forumId;
	public ushort GroupId { get; } = groupId;
	public string Name { get; } = name;
}
