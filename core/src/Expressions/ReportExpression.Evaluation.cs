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
using System.Globalization;

using Zongsoft.Reporting.Data;

namespace Zongsoft.Reporting.Expressions;

partial class ReportExpression
{
	#region 常量定义
	private const int MAXIMUM_STEPS = 250000;
	private const int MAXIMUM_LENGTH = 65536;
	#endregion

	#region 公共方法
	/// <summary>只使用固定上下文中的标量和已封存批次求值。</summary>
	/// <param name="context">本次试算或输出的上下文。</param>
	/// <param name="cancellation">取消令牌。</param>
	/// <returns>公式的标量结果，空值保留为空。</returns>
	public object? Evaluate(Context context, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		cancellation.ThrowIfCancellationRequested();

		if(!ReferenceEquals(_definition, context.Definition) || this.EvaluationScope switch
		{
			Scope.Row => context.Name != _resultName || context.Row.IsDefault,
			Scope.Group => context.Name != _resultName || context.Group == null,
			Scope.Page => context.Number == 0,
			_ => false,
		})
			throw MissingContext();

		return new Evaluation(context, cancellation).Execute(_root);
	}

	/// <summary>按报表文化和有限的格式串输出标量，空值输出空文本。</summary>
	/// <param name="value">报表标量。</param>
	/// <param name="format">格式串，标准数值格式最多两位精度数字。</param>
	/// <param name="culture">报表的文化信息。</param>
	/// <returns>格式化文本。</returns>
	public static string Format(object? value, string? format, CultureInfo culture)
	{
		ArgumentNullException.ThrowIfNull(culture);
		if(format is { Length: > 96 } || format?.Contains('\0') == true)
			throw Limit();

		if(value is long or decimal && format is { Length: > 3 } && char.IsAsciiLetter(format[0]) && char.IsAsciiDigit(format[1]))
			throw Limit();

		var text = value switch
		{
			null => string.Empty,
			string source => source,
			bool boolean => boolean.ToString(),
			long number => number.ToString(format, culture),
			decimal number => number.ToString(format, culture),
			DateOnly date => date.ToString(format, culture),
			DateTimeOffset instant => instant.ToString(format, culture),
			_ => throw MissingContext(),
		};

		return text.Length <= MAXIMUM_LENGTH ? text : throw Limit();
	}
	#endregion

	#region 私有方法
	private static InvalidOperationException MissingContext() => new(Properties.Resources.Expression_Context_Message);
	private static InvalidDataException Limit() => new(Properties.Resources.Expression_Limit_Message);
	#endregion

	#region 求值过程
	private sealed class Evaluation(Context context, CancellationToken cancellation)
	{
		private int _remaining = MAXIMUM_STEPS;

		internal object? Execute(Node node)
		{
			this.Step();
			var result = this.Evaluate(node);

			if(result is string text)
			{
				_remaining -= text.Length;
				if(text.Length > MAXIMUM_LENGTH || _remaining < 0)
					throw Limit();
			}

			if(node.Type == FieldType.Decimal && result is long number)
				return (decimal)number;
			return result;
		}

		private object? Evaluate(Node node)
		{
			var arguments = node.Arguments;
			switch(node.Operation)
			{
				case Operation.Literal:
					return node.Value;
				case Operation.Parameter:
					return context.Parameters.TryGetValue((string)node.Value!, out var parameter) ? parameter : null;
				case Operation.Global:
					return (BuiltinField)node.Value! switch
					{
						BuiltinField.ReportName => context.Definition.Name,
						BuiltinField.ReportTitle => context.Definition.Title,
						BuiltinField.ExecutionTime => context.ExecutionTime,
						BuiltinField.PageNumber => (long)context.Number,
						BuiltinField.TotalPages => (long)context.Total,
						_ => throw MissingContext(),
					};
				case Operation.Field:
					return context.Row[node.Index];
				case Operation.If:
					return this.Execute(arguments[0]) is true ? this.Execute(arguments[1]) : this.Execute(arguments[2]);
				case Operation.Coalesce:
					return this.Execute(arguments[0]) ?? this.Execute(arguments[1]);
				case Operation.IsNull:
					return this.Execute(arguments[0]) == null;
				case Operation.Format:
					return Format(this.Execute(arguments[0]), (string?)this.Execute(arguments[1]), context.Culture);
				case Operation.Concat:
					var buffer = new StringBuilder();
					foreach(var item in arguments)
					{
						var text = Format(this.Execute(item), null, context.Culture);
						if(text.Length > MAXIMUM_LENGTH - buffer.Length)
							throw Limit();

						buffer.Append(text);
					}

					return buffer.ToString();
				case >= Operation.Count:
					return this.Aggregate(node);
			}

			var left = this.Execute(arguments[0]);
			var right = this.Execute(arguments[1]);

			if(node.Operation == Operation.Equal)
				return left is long or decimal && right is long or decimal ? Number(left) == Number(right) : Equals(left, right);
			if(node.Operation == Operation.GreaterThan)
				return left != null && right != null && Number(left) > Number(right);
			if(left == null || right == null)
				return null;

			return node.Operation switch
			{
				Operation.Add => Number(left) + Number(right),
				Operation.Subtract => Number(left) - Number(right),
				Operation.Multiply => Number(left) * Number(right),
				Operation.Divide => Number(left) / Number(right),
				_ => throw MissingContext(),
			};
		}

		private object? Aggregate(Node node)
		{
			var field = node.Arguments[0];
			var result = (bool)node.Value! ? context.Group : context.Results.GetValueOrDefault((string)field.Value!);
			if(result == null)
				throw MissingContext();

			// 缓存命中也按相同批次和行数计费，保证重复试算的限额一致。
			if(result.Steps > _remaining)
				throw Limit();

			_remaining -= (int)result.Steps;
			var key = ((int)node.Operation, field.Index);
			if(result.Values.TryGetValue(key, out var previous))
				return previous;

			long count = 0;
			decimal? total = null;

			foreach(var batch in result.Batches)
			{
				cancellation.ThrowIfCancellationRequested();
				foreach(var row in batch.Rows)
				{
					cancellation.ThrowIfCancellationRequested();
					if(row[field.Index] is not { } value)
						continue;

					count++;
					if(node.Operation == Operation.Count)
						continue;

					var number = Number(value);
					total = node.Operation switch
					{
						Operation.Min => Math.Min(total ?? number, number),
						Operation.Max => Math.Max(total ?? number, number),
						_ => (total ?? 0) + number,
					};
				}
			}

			object? answer = node.Operation switch
			{
				Operation.Count => (object)count,
				Operation.Avg when count > 0 => total / count,
				_ => total,
			};

			cancellation.ThrowIfCancellationRequested();
			result.Values.TryAdd(key, answer);
			return answer;
		}

		private void Step()
		{
			cancellation.ThrowIfCancellationRequested();
			if(--_remaining < 0)
				throw Limit();
		}

		private static decimal Number(object value) => value is long number ? number : (decimal)value;
	}
	#endregion
}
