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

namespace Zongsoft.Reporting.Tests.Data;

public class DatasetRowReaderTests
{
	#region 静态变量
	private static readonly ResultSchema _schema = new([new("text", "Text", FieldType.String, false, FieldRole.Detail)]);
	private static readonly int _size = 64 + IntPtr.Size + 32 + 2;
	#endregion

	#region 组批与终结
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ProjectsOnceAcrossByteBoundariesAndConfirmsTheEndOnlyAfterDelivery(bool asynchronous)
	{
		var token = TestContext.Current.CancellationToken;
		string[] values = ["A", "B", "CCCCCCCC", "DDDDDDDD"];
		int opened = 0, projected = 0, ended = 0;
		var cutoff = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(8));
		var limits = new DatasetReader.Limits(4, 3, 3, 128 + _size * 2 + 1);
		await using var reader = asynchronous ?
			DatasetReader.FromAsyncRows(_schema, limits, current => Read(current).ToAsyncEnumerable(), Project, GetEndInfo) :
			DatasetReader.FromRows(_schema, limits, Read, Project, GetEndInfo);

		await using var iterator = reader.ReadAsync(token).GetAsyncEnumerator(token);
		Assert.Equal(0, opened);

		Assert.True(await iterator.MoveNextAsync());
		Assert.Equal(["A", "B"], iterator.Current.Rows.Select(row => (string)row[0]!));
		Assert.Equal(3, projected);

		Assert.True(await iterator.MoveNextAsync());
		Assert.Equal(values[2], Assert.Single(iterator.Current.Rows)[0]);
		Assert.Equal(4, projected);

		Assert.True(await iterator.MoveNextAsync());
		Assert.Equal(values[3], Assert.Single(iterator.Current.Rows)[0]);
		Assert.Equal(0, ended);
		Assert.False(reader.TryGetCompletion(out _));

		Assert.False(await iterator.MoveNextAsync());
		Assert.False(await iterator.MoveNextAsync());
		Assert.Equal(1, opened);
		Assert.Equal(4, projected);
		Assert.Equal(1, ended);

		Assert.True(reader.TryGetCompletion(out var completion));
		Assert.Equal(3, completion.BatchCount);
		Assert.Equal(4, completion.RowCount);
		Assert.Equal(4, completion.ExpectedRows);
		Assert.Equal("v7", completion.Version);
		Assert.Equal(cutoff.Offset, completion.CutoffTime!.Value.Offset);

		IEnumerable<string> Read(CancellationToken current)
		{
			opened++;
			Assert.True(current.CanBeCanceled);
			return values;
		}

		ImmutableArray<object?> Project(string text)
		{
			projected++;
			return [text];
		}

		DatasetReader.EndInfo GetEndInfo()
		{
			ended++;
			return new(values.Length, "v7", cutoff);
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task EmptySourceStillDeliversOneStructuredBatchAtZeroRowLimit(bool asynchronous)
	{
		var token = TestContext.Current.CancellationToken;
		var limits = new DatasetReader.Limits(0, 1, 1, 128) { MaxWorkingBytes = 128 };
		await using var reader = asynchronous ?
			DatasetReader.FromAsyncRows(_schema, limits, _ => AsyncEnumerable.Empty<string>(), text => [text]) :
			DatasetReader.FromRows(_schema, limits, _ => Array.Empty<string>(), text => [text]);

		var batch = await reader.ReadAsync(token).SingleAsync(token);

		Assert.Empty(batch.Rows);
		Assert.Same(_schema, batch.Schema);
		Assert.True(reader.TryGetCompletion(out var completion));
		Assert.Equal(0, completion.RowCount);
		Assert.Equal(1, completion.BatchCount);
		Assert.Null(completion.ExpectedRows);
	}

	[Theory]
	[InlineData(0, 1, 1, 0)]
	[InlineData(1, 1, 1, 1)]
	[InlineData(2, 1, 1, 1)]
	[InlineData(2, 1, 2, 2)]
	public async Task DetectsRowsBeyondTheLimitEvenAfterAnExactlyFullBatch(long rows, long batches, int batchRows, int projections)
	{
		var token = TestContext.Current.CancellationToken;
		int projected = 0, ended = 0;
		var limits = new DatasetReader.Limits(rows, batches, batchRows, 128 + _size + 1);
		await using var reader = DatasetReader.FromRows(_schema, limits, _ => new[] { "A", "B" },
			value =>
			{
				projected++;
				return [value];
			}, () => new(++ended));

		await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());

		Assert.Equal(projections, projected);
		Assert.Equal(0, ended);
		Assert.False(reader.TryGetCompletion(out _));
	}
	#endregion

	#region 预算与清理
	[Theory]
	[InlineData(true, true)]
	[InlineData(true, false)]
	[InlineData(false, false)]
	public async Task AccountsForThePendingRowAndReleasesAllReservations(bool shared, bool exact)
	{
		var token = TestContext.Current.CancellationToken;
		int peak = 128 + _size * 2;
		var budget = new DatasetExecutor.Budget(peak);
		var limits = new DatasetReader.Limits(2, 2, 2, 128 + _size + 1) { Budget = shared ? budget : null };
		var smaller = limits.WithMaxWorkingBytes(exact ? peak : peak - 1);
		Assert.Throws<ArgumentOutOfRangeException>(() => smaller.WithMaxWorkingBytes(peak + 1));

		await using var reader = DatasetReader.FromRows(_schema, smaller, _ => new[] { "A", "B" }, value => [value]);
		await using var iterator = reader.ReadAsync(token).GetAsyncEnumerator(token);

		if(exact)
		{
			Assert.True(await iterator.MoveNextAsync());
			Assert.False(budget.TryReserve(1));
			Assert.True(await iterator.MoveNextAsync());
			Assert.True(budget.TryReserve(_size));
			budget.Release(_size);
			Assert.False(await iterator.MoveNextAsync());
		}
		else
			await Assert.ThrowsAsync<InsufficientMemoryException>(() => iterator.MoveNextAsync().AsTask());

		Assert.Equal(exact, reader.TryGetCompletion(out _));
		Assert.True(budget.TryReserve(peak));
		budget.Release(peak);
	}

	[Theory]
	[InlineData("large")]
	[InlineData("width")]
	[InlineData("type")]
	[InlineData("throw")]
	[InlineData("null")]
	public async Task InvalidProjectionClosesTheEnumeratorAndCannotCommit(string mode)
	{
		var token = TestContext.Current.CancellationToken;
		int closed = 0, ended = 0;
		var failure = new IOException("projection");
		var limits = new DatasetReader.Limits(1, 1, 1, 128 + _size);
		await using var reader = DatasetReader.FromRows(_schema, limits, _ => Rows(), value => mode switch
		{
			"large" => [value + value],
			"width" => default,
			"type" => [1L],
			_ => throw failure,
		}, () => new(++ended));

		if(mode == "throw")
		{
			var error = await Assert.ThrowsAsync<IOException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());
			Assert.Same(failure, error);
			Assert.Equal(1L, error.Data["Row"]);
		}
		else
			await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());

		Assert.Equal(1, closed);
		Assert.Equal(0, ended);
		Assert.False(reader.TryGetCompletion(out _));

		IEnumerable<string?> Rows()
		{
			try
			{
				yield return mode == "null" ? null : "A";
			}
			finally
			{
				closed++;
			}
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task StoppingAfterAFullBatchDoesNotProbeTheNextRowOrTakeEndInfo(bool cancel)
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		int moved = 0, closed = 0, ended = 0;
		await using var reader = DatasetReader.FromAsyncRows(_schema, new(2, 2, 2, 128 + _size), _ => Rows(),
			value => [value], () => new(++ended));
		await using var iterator = reader.ReadAsync(stop.Token).GetAsyncEnumerator(stop.Token);
		Assert.True(await iterator.MoveNextAsync());

		if(cancel)
		{
			await stop.CancelAsync();
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => iterator.MoveNextAsync().AsTask());
		}

		await iterator.DisposeAsync();
		Assert.Equal(1, moved);
		Assert.Equal(1, closed);
		Assert.Equal(0, ended);
		Assert.False(reader.TryGetCompletion(out _));

		async IAsyncEnumerable<string> Rows()
		{
			try
			{
				await Task.Yield();
				moved++;
				yield return "A";
				moved++;
				yield return "B";
			}
			finally
			{
				closed++;
			}
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RejectsMissingEndInformationOrAnIncorrectTotal(bool missing)
	{
		var token = TestContext.Current.CancellationToken;
		int ended = 0;
		await using var reader = DatasetReader.FromRows(_schema, new(1, 1, 1, 512), _ => new[] { "A" }, value => [value], () =>
		{
			ended++;
			return missing ? null! : new(0);
		});

		await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(token).ToListAsync(token).AsTask());

		Assert.Equal(1, ended);
		Assert.False(reader.TryGetCompletion(out _));
	}
	#endregion

	#region 工厂契约
	[Fact]
	public async Task UnstartedReadersNeverAcquireARowSourceAndRejectCombinedDelegates()
	{
		int opened = 0;
		var limits = new DatasetReader.Limits(1, 1, 1, 512);
		Func<CancellationToken, IEnumerable<string>> read = _ => new[] { (++opened).ToString() };
		Func<string, ImmutableArray<object?>> project = text => [text];
		Func<DatasetReader.EndInfo> end = () => new();

		Assert.Throws<ArgumentException>("read", () => DatasetReader.FromRows(_schema, limits, read + read, project));
		Assert.Throws<ArgumentException>("project", () => DatasetReader.FromRows(_schema, limits, read, project + project));
		Assert.Throws<ArgumentException>("getEndInfo", () => DatasetReader.FromRows(_schema, limits, read, project, end + end));
		Assert.Throws<ArgumentNullException>("getEndInfo", () => DatasetReader.FromRows(_schema, limits, read, project, null!));

		var reader = DatasetReader.FromRows(_schema, limits, read, project, end);
		await reader.DisposeAsync();

		Assert.Equal(0, opened);
		Assert.False(reader.TryGetCompletion(out _));
	}
	#endregion
}
