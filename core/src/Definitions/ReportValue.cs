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

namespace Zongsoft.Reporting.Definitions;

/// <summary>以显式分支区分属性的字面值与公式，保留原始文本。</summary>
/// <typeparam name="T">属性的目标类型。</typeparam>
public abstract class ReportValue<T>
{
	private ReportValue() { }

	/// <summary>指定字面值。</summary>
	/// <param name="value">字面值。</param>
	public sealed class Literal(T value) : ReportValue<T>
	{
		/// <summary>获取字面值。</summary>
		public T Value { get; } = value ?? throw new ArgumentNullException(nameof(value));

		public override string ToString() => $"Literal({typeof(T).Name})";
	}

	/// <summary>指定返回目标类型的公式。</summary>
	/// <param name="language">公式语言标识。</param>
	/// <param name="text">未经求值的公式正文。</param>
	public sealed class Formula(string language, string text) : ReportValue<T>
	{
		/// <summary>获取公式语言标识。</summary>
		public string Language { get; } = DefinitionUtility.Name(language);
		/// <summary>获取未经求值的公式正文。</summary>
		public string Text { get; } = DefinitionUtility.Text(text);

		public override string ToString() => $"Formula({this.Language})";
	}
}
