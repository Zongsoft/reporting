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
using Zongsoft.Reporting.Data.Calculations;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Data.Calculations;

public class CalculationFunctionTests
{
	[Fact]
	public void ExactRevisionCreatesIsolatedInstancesAndPreservesLabels()
	{
		var signature = ReportCompiler.Dependencies.Function.Compare;
		Assert.False(CalculationFunction.Factory.TryGet(new(signature.Reference, 2), out _));
		Assert.True(CalculationFunction.Factory.TryGet(new(signature.Reference, 1), out var factory));
		Assert.Same(signature, factory.Descriptor);
		var budget = new DatasetExecutor.Budget(1024);

		using(var first = factory.Create(budget, 1))
		using(var second = factory.Create(budget, 1))
		{
			Assert.NotSame(first, second);
			first.Accumulate(0, ["A"], [40m]);
			second.Accumulate(1, ["A"], [30m]);
			first.Accumulate(0, ["A"], [60m]);
			second.Accumulate(1, ["A"], [65m]);
			Assert.Equal(["A", 100m, null, null], Assert.Single(first.GetRows()));
			Assert.Equal(["A", null, 95m, null], Assert.Single(second.GetRows()));
			Assert.True(budget.Available < 1024);
		}

		Assert.Equal(1024, budget.Available);
		Assert.Equal(signature.Schema, signature.CreateCalculation("result", "a", "b").Schema);
	}

	[Fact]
	public void ChargesOnlyNewGroupsAndRejectsOverflowAtOutput()
	{
		var budget = new DatasetExecutor.Budget(1024);
		Assert.True(CalculationFunction.Factory.TryGet(new("builtin/compare", 1), out var factory));
		using var instance = factory.Create(budget, 1);
		instance.Accumulate(0, ["A"], [1.000m]);
		var available = budget.Available;

		for(int i = 0; i < 101; i++)
			instance.Accumulate(0, ["A"], [9999999999999999.99m]);

		Assert.Equal(available, budget.Available);
		Assert.Throws<InvalidDataException>(() => instance.Accumulate(1, ["B"], [0m]));
		Assert.Throws<OverflowException>(() => instance.GetRows().Single());
	}

	[Fact]
	public async Task TwoCalculationsReuseASingleSlotAndBudgetEachOutput()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("a", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Datasets.Add(new("b", new DatasetBinding.Supplied("rows"), ReportSamples.Schema));
		builder.Calculations.Add(ReportDefinition.Calculation.Compare("first", "a", "b"));
		builder.Calculations.Add(ReportDefinition.Calculation.Compare("second", "b", "a"));
		var plan = ReportCompiler.Compile(builder.Build(), new(functions: [ReportCompiler.Dependencies.Function.Compare]), token).Plan!;
		var batch = new RecordBatch(ReportSamples.Schema, [["b", 2m], ["A", 7m], ["", -1.00m], ["A", -2.0m]]);
		int opens = 0;

		var slot = new ReportExecutor.Input.Slot("rows", batch.Schema, _ =>
		{
			opens++;
			return ValueTask.FromResult(DatasetReader.Create(batch.Schema, new[] { batch }.ToAsyncEnumerable()));
		});

		await using var result = await ReportExecutor.ExecuteAsync(plan, new([slot])
		{
			Limits = new() { MaxGroups = 3, BatchRows = 1, MaxTotalRows = 10 },
		}, token);

		foreach(var name in new[] { "first", "second", "first" })
		{
			var batches = await result.ReadAsync(name, token).ToArrayAsync(token);
			Assert.Equal(["", "A", "b"], batches.Select(item => Assert.Single(item.Rows)[0]));
			Assert.Equal(["A", 5m, 5m, 0m], batches[1].Rows[0]);
		}

		Assert.Equal(1, opens);
		await Assert.ThrowsAsync<InvalidDataException>(() => RunAsync(new() { MaxTotalRows = 9 }));
		await Assert.ThrowsAsync<InvalidDataException>(() => RunAsync(new() { MaxGroups = 2 }));
		await Assert.ThrowsAsync<InsufficientMemoryException>(() => RunAsync(new() { WorkingBytes = 64 }));
		await Assert.ThrowsAsync<InvalidDataException>(() => RunAsync(new() { BatchBytes = 128 }));

		Task RunAsync(ReportExecutor.Limits limits) => ReportExecutor.ExecuteAsync(plan, new([slot]) { Limits = limits }, token).AsTask();
	}

	[Fact]
	public async Task SplitsOutputAgainstRemainingBudgetAndRespectsRoleOrder()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportSamples.Create();
		foreach(string source in new[] { "a", "b" })
			builder.Datasets.Add(new(source, new DatasetBinding.Supplied(source), ReportSamples.Schema));

		builder.Calculations.Add(ReportDefinition.Calculation.Compare("first", "a", "b"));
		builder.Calculations.Add(ReportDefinition.Calculation.Compare("second", "b", "a"));
		var input = new ReportExecutor.Input([
			ReportExecutor.Input.Slot.From("a", new(ReportSamples.Schema, [["A", 100m], ["B", 2m]])),
			ReportExecutor.Input.Slot.From("b", new(ReportSamples.Schema, [["A", 95m], ["B", 2m]])),
		])
		{
			Limits = new() { WorkingBytes = 800 },
		};
		await using var result = await ReportExecutor.ExecuteAsync(builder.Build(), input, token);
		var first = await result.ReadAsync("first", token).ToArrayAsync(token);
		var second = await result.ReadAsync("second", token).ToArrayAsync(token);
		Assert.Equal(2, first.Length);
		Assert.Equal(5m, Assert.Single(first[0].Rows)[3]);
		Assert.Equal(-5m, Assert.Single(second[0].Rows)[3]);
	}
}
