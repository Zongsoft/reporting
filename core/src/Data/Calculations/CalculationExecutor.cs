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

using Zongsoft.Reporting.Runtime;

namespace Zongsoft.Reporting.Data.Calculations;

internal static class CalculationExecutor
{
	/// <summary>输出按对象行的同一套规则组批。只有消费完整的所有角色后才能开始交付。</summary>
	internal static DatasetReader Open(CalculationFunction.Factory factory, ReportPlan.Calculation step,
		ResultSchema schema, CalculationInput[] inputs, DatasetReader.Limits limits, int maxGroups)
	{
		long count = 0;
		long nextSize = 0;
		return DatasetReader.FromCalculation(schema, limits, ReadAsync, () => new(count), () => nextSize);

		async IAsyncEnumerable<ImmutableArray<object?>> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellation)
		{
			using var function = factory.Create(limits.Budget!, Math.Min(limits.MaxRows, maxGroups));
			long space = 64L + (long)IntPtr.Size * (factory.Descriptor.Keys.Length + factory.Descriptor.Measures.Length);
			if(!limits.Budget!.TryReserve(space))
				throw new InsufficientMemoryException(Properties.Resources.Execution_Memory_Message);

			try
			{
				var keys = new object?[factory.Descriptor.Keys.Length];
				var measures = new object?[factory.Descriptor.Measures.Length];

				for(int i = 0; i < inputs.Length; i++)
				{
					var role = step.Inputs[i];
					var input = inputs[i];
					long rows = 0;

					var iterator = input.Batches.GetAsyncEnumerator(cancellation);
					Exception? failure = null;

					try
					{
						while(await iterator.MoveNextAsync())
						{
							foreach(var row in iterator.Current.Rows)
							{
								cancellation.ThrowIfCancellationRequested();

								for(int j = 0; j < keys.Length; j++)
									keys[j] = row[role.Keys[j]];

								for(int j = 0; j < measures.Length; j++)
									measures[j] = row[role.Measures[j]];

								function.Accumulate(i, keys, measures);
								rows = checked(rows + 1);
							}
						}
					}
					catch(Exception error)
					{
						failure = error;
						throw;
					}
					finally
					{
						await DatasetExecutor.DisposeAsync(iterator, failure);
					}

					if(rows != input.RowCount)
						throw new InvalidDataException(Properties.Resources.Execution_Unconsumed_Message);
				}

				Array.Clear(keys);
				Array.Clear(measures);
			}
			finally
			{
				limits.Budget.Release(space);
			}

			count = function.Count;

			foreach(var row in function.GetRows())
			{
				cancellation.ThrowIfCancellationRequested();
				nextSize = function.NextRowBytes;
				yield return row;
			}
		}
	}
}
