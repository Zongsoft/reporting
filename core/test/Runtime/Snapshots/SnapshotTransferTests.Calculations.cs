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

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Runtime.Snapshots;

partial class SnapshotTransferTests
{
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task FailedInputNeverSealsEvenWhenACustomFunctionSwallowsTheError(bool builtin)
	{
		var token = TestContext.Current.CancellationToken;
		var primary = new IOException();
		var store = new Store { Reading = Task.FromException(primary), CloseError = builtin ? new IOException() : null };
		var slot = Rows();
		bool swallowed = false;
		var input = new ReportExecutor.Input([slot])
		{
			Calculate = async (item, inputs, cancellation) =>
			{
				try
				{
					await foreach(var batch in inputs[0].Batches.WithCancellation(cancellation))
						Assert.Fail();
				}
				catch(IOException)
				{
					swallowed = true;
					store.Reading = null;
				}

				await foreach(var batch in inputs[1].Batches.WithCancellation(cancellation))
					Assert.Single(batch.Rows);

				return DatasetReader.Create(item.Schema, new[] { new RecordBatch(item.Schema, []) }.ToAsyncEnumerable());
			},
		};

		var task = ReportExecutor.ExecuteAsync(CreateComparison(builtin), input, store, store.Key, "report", 1, token).AsTask();

		if(builtin)
			Assert.Same(primary, await Assert.ThrowsAsync<IOException>(() => task));
		else
			await Assert.ThrowsAsync<InvalidDataException>(() => task);

		Assert.Equal(!builtin, swallowed);
		Assert.Equal(builtin ? 1 : 2, store.Opens);
		Assert.Equal(store.Opens, store.Closes);
		Assert.Equal(0, store.Seals);
		Assert.Equal(1, store.Disposals);
	}

	[Fact]
	public async Task RejectedSecondEnumerationCannotBeIgnored()
	{
		var token = TestContext.Current.CancellationToken;
		var store = new Store();
		var input = new ReportExecutor.Input([Rows()])
		{
			Calculate = async (item, inputs, cancellation) =>
			{
				foreach(var source in inputs)
				{
					await foreach(var batch in source.Batches.WithCancellation(cancellation))
						Assert.Single(batch.Rows);
				}

				Assert.Throws<InvalidOperationException>(() => inputs[0].Batches.GetAsyncEnumerator(cancellation));
				return DatasetReader.Create(item.Schema, new[] { new RecordBatch(item.Schema, []) }.ToAsyncEnumerable());
			},
		};

		await Assert.ThrowsAsync<InvalidDataException>(() => ReportExecutor.ExecuteAsync(CreateComparison(false), input, store, store.Key, "report", 1, token).AsTask());
		Assert.Equal(2, store.Closes);
		Assert.Equal(0, store.Seals);
	}

	[Fact]
	public async Task CancellationWhileReplayingInputClosesTheStream()
	{
		using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var store = new Store { Reading = gate.Task };
		var task = ReportExecutor.ExecuteAsync(CreateComparison(true), new([Rows()]), store, store.Key, "report", 1, source.Token).AsTask();
		Assert.Equal(1, store.Opens);
		await source.CancelAsync();
		gate.SetResult();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
		Assert.Equal(1, store.Closes);
		Assert.Equal(0, store.Seals);
		Assert.Equal(1, store.Disposals);
	}

	[Theory]
	[InlineData(127, 1024)]
	[InlineData(1024, 127)]
	public async Task RejectsImpossibleCalculationLimitsBeforeCreatingCandidate(int batchBytes, long workingBytes)
	{
		var token = TestContext.Current.CancellationToken;
		var store = new Store();
		int opens = 0;
		var slot = new ReportExecutor.Input.Slot("rows", ReportSamples.Schema, _ =>
		{
			opens++;
			throw new InvalidOperationException();
		});
		var input = new ReportExecutor.Input([slot]) { Limits = new() { BatchBytes = batchBytes, WorkingBytes = workingBytes } };
		var task = ReportExecutor.ExecuteAsync(CreateComparison(true), input, store, store.Key, "report", 1, token).AsTask();

		if(batchBytes < 128)
			await Assert.ThrowsAsync<InvalidDataException>(() => task);
		else
			await Assert.ThrowsAsync<InsufficientMemoryException>(() => task);

		Assert.Equal(0, store.Creates);
		Assert.Equal(0, opens);
	}

	private static ReportExecutor.Input.Slot Rows() => ReportExecutor.Input.Slot.From("rows", new(ReportSamples.Schema, [["A", 1m]]));

	private static ReportDefinition CreateComparison(bool builtin)
	{
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("actual", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Datasets.Add(new("alias", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		var comparison = ReportDefinition.Calculation.Compare("comparison", "actual", "alias");
		builder.Calculations.Add(builtin ? comparison : new(comparison.Name, new("host/custom", 1),
			comparison.Inputs, comparison.Keys, comparison.Measures, comparison.Schema));
		return builder.Build();
	}
}
