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

using System.Xml;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;
using System.Text.Encodings.Web;

using Form = Zongsoft.Reporting.Definitions.DefinitionContract.Form;
using Member = Zongsoft.Reporting.Definitions.DefinitionContract.Member;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionWriter
{
	private abstract class Emitter(Output output) : IDisposable
	{
		#region 语法操作
		public bool Overflow => output.Overflow;
		public abstract void Begin(Member? member, bool item);
		public abstract void End(Member? member, bool item);
		public abstract void BeginArray(Member member);
		public abstract void EndArray();
		public abstract void Write(Member member, bool value);
		public abstract void Write(Member member, int value);
		public abstract void Write(Member member, string value, CancellationToken cancellation);
		public abstract void Dispose();
		#endregion
	}

	private sealed class Json(Output output) : Emitter(output)
	{
		#region 私有变量
		private static readonly JsonWriterOptions _options = new()
		{
			Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
			MaxDepth = DefinitionContract.MAXIMUM_DEPTH,
			Indented = true,
			NewLine = "\n",
		};

		private readonly Utf8JsonWriter _writer = new(output, _options);
		#endregion

		#region 公共方法
		public override void Begin(Member? member, bool item)
		{
			if(member == null || item)
				_writer.WriteStartObject();
			else
				_writer.WriteStartObject(member.Name);

			this.Drain();
		}

		public override void End(Member? member, bool item) => _writer.WriteEndObject();
		public override void BeginArray(Member member) => _writer.WriteStartArray(member.Name);
		public override void EndArray() => _writer.WriteEndArray();

		public override void Write(Member member, bool value)
		{
			_writer.WriteBoolean(member.Name, value);
			this.Drain();
		}

		public override void Write(Member member, int value)
		{
			_writer.WriteNumber(member.Name, value);
			this.Drain();
		}

		public override void Write(Member member, string value, CancellationToken cancellation)
		{
			if(value.Length <= 1024)
			{
				_writer.WriteString(member.Name, value);
				this.Drain();
				return;
			}

			_writer.WritePropertyName(member.Name);
			var text = value.AsSpan();

			while(!text.IsEmpty && !this.Overflow)
			{
				cancellation.ThrowIfCancellationRequested();
				int count = Math.Min(1024, text.Length);

				if(char.IsHighSurrogate(text[count - 1]))
					count--;

				_writer.WriteStringValueSegment(text[..count], count == text.Length);
				text = text[count..];
				this.Drain();
			}
		}

		public override void Dispose() => _writer.Dispose();
		#endregion

		#region 私有方法
		private void Drain()
		{
			if(_writer.BytesPending >= 16384)
				_writer.Flush();
		}
		#endregion
	}

	private sealed class Xml(Output output) : Emitter(output)
	{
		#region 私有变量
		private readonly XmlWriter _writer = XmlWriter.Create(output, new XmlWriterSettings
		{
			Encoding = new UTF8Encoding(false, true),
			Indent = true,
			IndentChars = "  ",
			NewLineChars = "\n",
			NewLineHandling = NewLineHandling.Entitize,
			WriteEndDocumentOnClose = false,
			CloseOutput = false,
		});
		private char[]? _characters;
		#endregion

		#region 结构方法
		public override void Begin(Member? member, bool item)
		{
			if(member == null)
			{
				_writer.WriteStartDocument();
				_writer.WriteStartElement(DefinitionContract.Names.Report);
			}
			else if(!item)
				_writer.WriteStartElement(member.Name);
			else if(member.ItemName != null)
				_writer.WriteStartElement(member.ItemName);
		}

		public override void End(Member? member, bool item)
		{
			// 混合组件由具体分支形成 XML 元素，不再包裹一个匿名集合项。
			if(!item || member?.ItemName != null)
				_writer.WriteEndElement();

			if(member == null)
				_writer.WriteEndDocument();
		}

		public override void BeginArray(Member member) => _writer.WriteStartElement(member.Name);
		public override void EndArray() => _writer.WriteEndElement();
		#endregion

		#region 标量方法
		public override void Write(Member member, bool value) => this.Write(member, value ? "true" : "false", default);

		public override void Write(Member member, int value)
		{
			_writer.WriteStartAttribute(member.Name);
			_writer.WriteValue(value);
			_writer.WriteEndAttribute();
		}

		public override void Write(Member member, string value, CancellationToken cancellation)
		{
			if(member.Form == Form.Attribute)
			{
				_writer.WriteAttributeString(member.Name, value);
				return;
			}

			if(member.Form == Form.Element)
				_writer.WriteStartElement(member.Name);

			if(value.Length is > 0 and <= 1024)
				_writer.WriteString(value);
			else if(value.Length > 1024)
			{
				_characters ??= new char[1024];
				var text = value.AsSpan();

				while(!text.IsEmpty && !this.Overflow)
				{
					cancellation.ThrowIfCancellationRequested();
					int count = Math.Min(_characters.Length, text.Length);

					if(char.IsHighSurrogate(text[count - 1]))
						count--;

					text[..count].CopyTo(_characters);
					_writer.WriteChars(_characters, 0, count);
					text = text[count..];
				}
			}

			if(member.Form == Form.Element)
				_writer.WriteEndElement();
		}

		public override void Dispose() => _writer.Dispose();
		#endregion
	}
}
