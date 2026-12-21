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
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data.Calculations;

/// <summary>由一次计算独占。算法只能取得当前角色获准的键和度量。</summary>
internal abstract class CalculationFunction : IDisposable
{
	#region 算法契约
	internal abstract void Accumulate(int role, ReadOnlySpan<object?> keys, ReadOnlySpan<object?> measures);
	internal long NextRowBytes { get; private protected set; }
	internal abstract int Count { get; }
	internal abstract IEnumerable<ImmutableArray<object?>> GetRows();
	public abstract void Dispose();
	#endregion

	#region 工厂
	internal sealed class Factory
	{
		private static readonly Factory _compare = new(ReportCompiler.Dependencies.Function.Compare, static (budget, groups) => new CompareFunction(budget, groups));
		private readonly Func<DatasetExecutor.Budget, long, CalculationFunction> _create;

		private Factory(ReportCompiler.Dependencies.Function descriptor, Func<DatasetExecutor.Budget, long, CalculationFunction> create)
		{
			this.Descriptor = descriptor;
			_create = create;
		}

		internal ReportCompiler.Dependencies.Function Descriptor { get; }

		internal static bool TryGet(RevisionReference reference, [NotNullWhen(true)] out Factory? factory)
		{
			factory = reference == _compare.Descriptor.ToReference() ? _compare : null;
			return factory != null;
		}

		internal CalculationFunction Create(DatasetExecutor.Budget budget, long maxGroups) => _create(budget, maxGroups);
	}
	#endregion
}
