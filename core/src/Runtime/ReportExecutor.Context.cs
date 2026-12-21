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
using Zongsoft.Reporting.Data.Calculations;

namespace Zongsoft.Reporting.Runtime;

partial class ReportExecutor
{
	/// <summary>冻结本次执行的结果顺序、共享关系和来源。所有绑定检查均先于打开来源和创建候选。</summary>
	internal sealed class Context : IDisposable
	{
		#region 私有变量
		private readonly ReportPlan _plan;
		private readonly ParameterValues _parameters;
		private readonly Input.Slot[] _slots;
		private readonly long[] _counts;
		private readonly CalculationFunction.Factory?[] _factories;
		private QueryHost.Prepared?[] _queries = [];
		private long _rows;
		#endregion

		#region 构造函数
		internal Context(ReportPlan plan, Input input)
		{
			ArgumentNullException.ThrowIfNull(plan);
			ArgumentNullException.ThrowIfNull(input);
			ArgumentNullException.ThrowIfNull(input.Limits);
			input.Limits.Validate();

			_plan = plan;
			_parameters = ParameterValues.Bind(plan.Definition.Parameters, input.Parameters);
			_slots = new Input.Slot[plan.Slots.Length];
			_counts = new long[plan.Producers.Length];
			_factories = new CalculationFunction.Factory?[plan.Calculations.Length];
			this.Input = input;
			this.Budget = new(input.Limits.WorkingBytes);

			for(int i = 0; i < plan.Datasets.Length; i++)
			{
				var step = plan.Datasets[i];
				if(step.Slot >= 0)
				{
					var name = plan.Slots[step.Slot];
					if(!input.Slots.TryGetValue(name, out var slot) || plan.Results[i].Schema != slot.Schema)
						throw BindingError(name);

					_slots[step.Slot] = slot;
				}
				else if(step.Query >= 0 ? input.Host == null : input.Query == null || !input.Query.HasSingleTarget)
					throw BindingError(plan.ResultNames[i]);
			}

			if(input.Slots.Count != _slots.Length)
				throw BindingError(input.Slots.Keys.First(name => !plan.Slots.Contains(name)));

			for(int i = 0; i < _factories.Length; i++)
			{
				var function = plan.Calculations[i].Function;
				if(function == null)
				{
					if(input.Calculate == null || !input.Calculate.HasSingleTarget)
						throw BindingError(plan.Definition.Calculations[i].Name);
				}
				else if(CalculationFunction.Factory.TryGet(function.ToReference(), out var factory) &&
					factory.Descriptor.Requirement.Digest == function.Requirement.Digest)
					_factories[i] = factory;
				else
					throw BindingError(plan.Definition.Calculations[i].Name);
			}
		}
		#endregion

		#region 内部属性
		internal Input Input { get; }
		internal DatasetExecutor.Budget Budget { get; }
		internal ImmutableArray<(string Name, int Body, ResultSchema Schema)> Results => _plan.Results;
		internal int BodyCount => _plan.Producers.Length;
		internal long RowLimit => Math.Min(this.Input.Limits.MaxRows, this.Input.Limits.MaxTotalRows - _rows);
		#endregion

		#region 内部方法
		internal async ValueTask PrepareAsync(CancellationToken cancellation)
		{
			if(_factories.Any(factory => factory != null))
			{
				if(this.Input.Limits.BatchBytes < RecordBatch.OVERHEAD)
					throw new InvalidDataException(Properties.Resources.Dataset_BatchTooSmall_Message);
				if(this.Budget.Available < RecordBatch.OVERHEAD)
					throw new InsufficientMemoryException(Properties.Resources.Execution_Memory_Message);
			}

			if(!_plan.Queries.IsEmpty)
				_queries = await this.Input.Host!.PrepareAsync(_plan, _parameters, this.Budget, cancellation);

			cancellation.ThrowIfCancellationRequested();
		}

		internal void CheckProducer(int ordinal, int next)
		{
			if((uint)next >= (uint)_plan.Producers.Length || _plan.Producers[next] != ordinal)
				throw new InvalidOperationException(Properties.Resources.Execution_Unavailable_Message);
		}

		internal async ValueTask ExecuteAsync(IStorage storage, CancellationToken cancellation)
		{
			foreach(int ordinal in _plan.Producers)
			{
				cancellation.ThrowIfCancellationRequested();

				if(ordinal < _plan.Definition.Datasets.Count)
				{
					var writer = storage.CreateWriter(ordinal);
					await DatasetExecutor.ExecuteAsync(token => this.OpenAsync(ordinal, token), writer, cancellation);

					if(_queries.Length != 0)
						this.ReleaseQuery(ordinal);

					this.Complete(ordinal, writer.RowCount);
				}
				else
					await this.CalculateAsync(storage, ordinal, cancellation);
			}

			cancellation.ThrowIfCancellationRequested();
		}
		#endregion

		#region 私有方法
		private static ArgumentException BindingError(string name) => new(string.Format(Properties.Resources.Execution_Binding_Message, name));

		private void ReleaseQuery(int ordinal)
		{
			if(_queries[ordinal] is { } prepared)
			{
				_queries[ordinal] = null;
				this.Budget.Release(prepared.Reserved);
			}
		}

		private void Complete(int ordinal, long rows)
		{
			_counts[this.Results[ordinal].Body] = rows;
			_rows = checked(_rows + rows);
		}

		private DatasetReader.Limits GetLimits()
		{
			var options = this.Input.Limits;
			return new DatasetReader.Limits(this.RowLimit, options.MaxBatches, options.BatchRows, options.BatchBytes)
			{
				Budget = this.Budget,
				MaxWorkingBytes = this.Budget.Available,
			};
		}

		private ValueTask<DatasetReader> OpenAsync(int ordinal, CancellationToken cancellation)
		{
			var step = _plan.Datasets[ordinal];
			var limits = this.GetLimits();

			if(step.Slot >= 0)
				return _slots[step.Slot].OpenAsync(limits, cancellation);
			if(step.Query >= 0)
				return this.Input.Host!.OpenAsync(_queries[ordinal]!, limits, cancellation);

			return this.Input.Query!(_plan.Definition.Datasets[ordinal], _parameters, cancellation);
		}

		private async ValueTask CalculateAsync(IStorage storage, int ordinal, CancellationToken cancellation)
		{
			var index = ordinal - _plan.Datasets.Length;
			var calculation = _plan.Definition.Calculations[index];
			var step = _plan.Calculations[index];
			var readers = new List<DatasetReader>(step.Inputs.Length);
			var inputs = new CalculationInput[step.Inputs.Length];
			Exception? failure = null;

			try
			{
				for(int i = 0; i < inputs.Length; i++)
				{
					var item = step.Inputs[i];
					int position = item.Result;
					var schema = this.Results[position].Schema;
					long count = _counts[this.Results[position].Body];
					var reader = DatasetReader.Create(schema, storage.ReadAsync(position, cancellation), new(count));
					readers.Add(reader);
					inputs[i] = new CalculationInput(item.Alias, schema, count, reader.ReadAsync(cancellation));
				}

				var writer = storage.CreateWriter(ordinal);
				await DatasetExecutor.ExecuteAsync(token => _factories[index] is { } factory ?
					ValueTask.FromResult(CalculationExecutor.Open(factory, step, calculation.Schema, inputs, this.GetLimits(), this.Input.Limits.MaxGroups)) :
					this.Input.Calculate!(calculation, inputs, token), writer, Verify, cancellation);
				this.Complete(ordinal, writer.RowCount);
			}
			catch(Exception error)
			{
				failure = error;
				throw;
			}
			finally
			{
				foreach(var reader in readers)
					await DatasetExecutor.DisposeAsync(reader, failure);
			}

			void Verify()
			{
				foreach(var reader in readers)
				{
					if(reader.Rejected || !reader.TryGetCompletion(out _))
						throw new InvalidDataException(Properties.Resources.Execution_Unconsumed_Message);
				}
			}
		}
		#endregion

		#region 资源释放
		public void Dispose()
		{
			// 正常结束的查询已经逐项归还。创建存储或执行中断时，接管尚未完成的各项。
			for(int i = 0; i < _queries.Length; i++)
				this.ReleaseQuery(i);

			_queries = [];
		}
		#endregion
	}
}
