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
using System.Text.Json;

using Node = Zongsoft.Reporting.Definitions.DefinitionContract.Node;
using Form = Zongsoft.Reporting.Definitions.DefinitionContract.Form;
using Token = Zongsoft.Reporting.Definitions.DefinitionScalar.Token;
using Names = Zongsoft.Reporting.Definitions.DefinitionContract.Names;
using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionReader
{
	private sealed partial class Context
	{
		#region JSON 读取
		private ReportDefinition? ReadJson(ReadOnlySpan<byte> input, int start)
		{
			try
			{
				var json = new Json(input, start);
				this.Probe(ref json);
				json = new Json(input, start);
				json.Read(this);
				int root = this.Add(-1, json.Point);
				return (ReportDefinition?)this.JsonObject(ref json, DefinitionContract.Report, root);
			}
			catch(JsonException exception)
			{
				this.Stop(Factory.FormatSyntax(), Json.Error(input, start, exception));
				throw;
			}
		}

		// 第一遍确认根和版本，不能因为 version 位于文件尾就先按当前模型解释正文。
		private void Probe(ref Json json)
		{
			json.Read(this);
			var root = json.Point;

			if(json.Reader.TokenType != JsonTokenType.StartObject)
				this.Stop(Factory.FormatRoot(), root.At(""));

			Header header = default;

			while(json.Read(this))
			{
				if(json.Reader.CurrentDepth != 1 || json.Reader.TokenType != JsonTokenType.PropertyName)
					continue;

				// 转义的键可能含有孤立代理项。探测阶段略过无法解码的键，在模型读取时按所属节点诊断。
				if(!json.Reader.ValueIsEscaped && !json.Reader.ValueTextEquals("version"u8) && !json.Reader.ValueTextEquals("formatVersion"u8))
					continue;

				var name = json.String();

				if(name is Names.Version or "formatVersion")
				{
					var key = json.Point;
					json.Read(this);
					this.VersionMember(ref header, name, key, json.Point, json.Reader.TokenType == JsonTokenType.String ? json.String() : null);
				}
			}

			this.CheckHeader(header, root);
		}

		private object? JsonObject(ref Json json, Node node, int id, Dictionary<string, int>? names = null, Scope? parent = null)
		{
			var scope = this.Enter(node, id, names);

			while(json.Read(this) && json.Reader.TokenType != JsonTokenType.EndObject)
			{
				var key = json.Point;
				int index = json.IndexOf(node, out var name);
				json.Read(this);

				if(name == null)
				{
					this.Report(Factory.FormatCharacter(_map.Path(id)), _map.Locate(id, key, true));
					json.Skip(this);
					continue;
				}

				int child = this.Select(scope, index, key, json.Point, name);

				if(child < 0)
				{
					json.Skip(this);
					continue;
				}

				var member = node.Members[index];
				var token = json.Reader.TokenType;

				if(member.Form == Form.Object && token == JsonTokenType.StartObject)
					this.JsonObject(ref json, member.Target!, child, node.IsChoice ? names : null, scope);
				else if(member.Form == Form.Collection && token == JsonTokenType.StartArray)
					this.JsonCollection(ref json, scope, index, child);
				else if(member.Scalar.HasValue && Matches(DefinitionScalar.GetToken(member.Scalar.Value), token))
				{
					string? text = token switch
					{
						JsonTokenType.True => "true",
						JsonTokenType.False => "false",
						JsonTokenType.Number => Encoding.UTF8.GetString(json.Reader.ValueSpan),
						_ => json.String(),
					};

					if(text == null)
					{
						scope.Slots[index].State = State.Invalid;
						this.Report(Factory.FormatCharacter(_map.Path(child)), _map.Locate(child));
					}
					else
						this.Scalar(scope, index, text);
				}
				else
				{
					scope.Slots[index].State = State.Invalid;
					this.Report(Factory.FormatType(_map.Path(child)), _map.Locate(child));
					json.Skip(this);
				}
			}

			return this.Leave(scope, parent);

			static bool Matches(Token expected, JsonTokenType token) => expected switch
			{
				Token.Boolean => token is JsonTokenType.True or JsonTokenType.False,
				Token.Number => token == JsonTokenType.Number,
				_ => token == JsonTokenType.String,
			};
		}

		private void JsonCollection(ref Json json, Scope scope, int index, int id)
		{
			var node = scope.Node.Members[index].Target!;
			var items = CreateList(node, out var names);
			int count = 0;

			while(json.Read(this) && json.Reader.TokenType != JsonTokenType.EndArray)
			{
				scope.Item = count;
				int item = this.Add(id, json.Point, item: count++);

				if(json.Reader.TokenType != JsonTokenType.StartObject)
				{
					this.Report(Factory.FormatType(_map.Path(item)), _map.Locate(item));
					json.Skip(this);
				}
				else if(this.JsonObject(ref json, node, item, names) is { } value)
					items.Add(value);
			}

			this.FinishCollection(scope, index, items, count);
		}
		#endregion

		#region 嵌套类型
		private ref struct Json(ReadOnlySpan<byte> input, int start)
		{
			#region 成员字段
			private readonly ReadOnlySpan<byte> _input = input;
			public Utf8JsonReader Reader = new(input, new JsonReaderOptions { MaxDepth = DefinitionContract.MAXIMUM_DEPTH + 1 });
			private int _offset;
			private int _line = 1;
			private int _column = 1;
			#endregion

			#region 公共属性
			public Anchor Point => this.At((int)this.Reader.TokenStartIndex);
			#endregion

			#region 公共方法
			public bool Read(Context context)
			{
				if(!this.Reader.Read())
					return false;

				if(this.Reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
					context.CheckDepth(this.Reader.CurrentDepth + 1, this.Point);

				return true;
			}

			public int IndexOf(Node node, out string? name)
			{
				if(this.Reader.ValueIsEscaped)
				{
					name = this.String();
					return name == null ? -1 : node.IndexOf(name);
				}

				for(int i = 0; i < node.Members.Length; i++)
				{
					name = node.Members[i].Name;

					if(this.Reader.ValueTextEquals(name))
						return i;
				}

				name = this.String();
				return -1;
			}

			public string? String()
			{
				try
				{
					return this.Reader.GetString();
				}
				catch(InvalidOperationException)
				{
					// 令牌类型已经检查，解码时可能遇到孤立的转义代理项。
					return null;
				}
			}

			public void Skip(Context context)
			{
				if(this.Reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
					return;

				int depth = this.Reader.CurrentDepth;

				while(this.Read(context) && this.Reader.CurrentDepth > depth)
				{
					// 深度检查也覆盖被跳过的子树。
				}
			}

			public static Location Error(ReadOnlySpan<byte> bytes, int bom, JsonException error)
			{
				int offset = 0;

				for(long line = 0; line < error.LineNumber && offset < bytes.Length; offset++)
				{
					if(bytes[offset] == '\n')
						line++;
				}

				var json = new Json(bytes, bom);
				return json.At(Math.Min(bytes.Length, offset + (int)(error.BytePositionInLine ?? 0))).At("");
			}
			#endregion

			#region 私有方法
			private Anchor At(int offset)
			{
				// 只解码尚未走过的原始片段，包括空白和未展开的转义。
				while(_offset < offset)
				{
					var span = _input[_offset..offset];
					int end = span.IndexOfAny((byte)'\n', (byte)'\r');

					if(end < 0)
					{
						_column += Encoding.UTF8.GetCharCount(span);
						_offset = offset;
						break;
					}

					_offset += end + 1;

					if(span[end] == '\r' && _offset < offset && _input[_offset] == '\n')
						_offset++;

					_line++;
					_column = 1;
				}

				return new Anchor(_line, _column, start + offset);
			}
			#endregion
		}
		#endregion
	}
}
