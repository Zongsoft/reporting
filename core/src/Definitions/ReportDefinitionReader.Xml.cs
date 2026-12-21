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
using System.Buffers;

using Node = Zongsoft.Reporting.Definitions.DefinitionContract.Node;
using Form = Zongsoft.Reporting.Definitions.DefinitionContract.Form;
using Names = Zongsoft.Reporting.Definitions.DefinitionContract.Names;
using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionReader
{
	private sealed partial class Context
	{
		#region XML 读取
		private char[]? _characters;
		private char[]? _tail;

		private ReportDefinition? ReadXml(byte[] input, int start, int length)
		{
			using var stream = new MemoryStream(input, start, length, false);
			using var text = new StreamReader(stream, new UTF8Encoding(false, true), false);
			using var xml = XmlReader.Create(text, new XmlReaderSettings
			{
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null,
				IgnoreComments = true,
				MaxCharactersInDocument = DefinitionContract.MAXIMUM_BYTES,
			});

			try
			{
				while(this.Next(xml) && xml.NodeType != XmlNodeType.Element)
				{
					if(xml.NodeType == XmlNodeType.XmlDeclaration && xml.GetAttribute("encoding") is string encoding &&
						!encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
						this.Stop(Factory.FormatEncoding(), Point(xml).At(""));
				}

				var root = Point(xml);

				if(xml.LocalName != Names.Report)
					this.Stop(Factory.FormatRoot(), root.At("/" + xml.Name));

				Header header = default;

				while(xml.MoveToNextAttribute())
				{
					if(xml.NamespaceURI.Length > 0)
						this.Stop(Factory.FormatNamespace(""), Point(xml).At("/report/@" + xml.Name));

					if(xml.Name is Names.Version or "formatVersion")
						this.VersionMember(ref header, xml.Name, Point(xml), Point(xml), xml.Value);
				}

				xml.MoveToElement();
				this.CheckHeader(header, root);
				int id = this.Add(-1, root);
				var result = (ReportDefinition?)this.XmlObject(xml, DefinitionContract.Report, id);

				while(this.Next(xml))
				{
					// 继续读取，拒绝额外的根或非法尾随内容。
				}

				return result;
			}
			catch(XmlException exception)
			{
				this.Stop(Factory.FormatSyntax(), new Location("", exception.LineNumber, exception.LinePosition, null, false));
				throw;
			}
			finally
			{
				if(_characters != null)
					ArrayPool<char>.Shared.Return(_characters, true);
			}
		}

		// 进入时停在开标签，返回时停在其闭标签或空元素上。只有所属容器移至下一项。
		private object? XmlObject(XmlReader xml, Node node, int id, Dictionary<string, int>? names = null, Scope? parent = null)
		{
			var scope = this.Enter(node, id, names);

			while(xml.MoveToNextAttribute())
			{
				int index = node.IndexOf(xml.LocalName);

				if(index >= 0 && node.Members[index].Form != Form.Attribute)
					index = -1;

				var point = Point(xml);

				if(this.Select(scope, index, point, point, xml.Name, true) >= 0)
					this.Scalar(scope, index, xml.Value);
			}

			xml.MoveToElement();

			if(node.Members[^1].Form == Form.Text)
				this.XmlText(xml, scope, node.Members.Length - 1);
			else if(!xml.IsEmptyElement)
			{
				while(this.Next(xml) && xml.NodeType != XmlNodeType.EndElement)
				{
					if(this.Ignore(xml, id))
						continue;

					int index = node.IndexOf(xml.Name);

					if(index >= 0 && node.Members[index].Form is Form.Attribute or Form.Text)
						index = -1;

					var point = Point(xml);
					int child = this.Select(scope, index, point, point, xml.Name);

					if(child < 0)
					{
						this.Skip(xml);
						continue;
					}

					var member = node.Members[index];

					switch(member.Form)
					{
						case Form.Collection:
							this.XmlCollection(xml, scope, index, child);
							break;
						case Form.Object:
							this.XmlObject(xml, member.Target!, child, parent: scope);
							break;
						default:
							this.XmlText(xml, scope, index);
							break;
					}
				}
			}

			return this.Leave(scope, parent);
		}

		private void XmlCollection(XmlReader xml, Scope scope, int index, int id)
		{
			var member = scope.Node.Members[index];
			var node = member.Target!;
			var items = CreateList(node, out var names);
			int count = 0;
			this.CheckAttributes(xml, id);

			if(!xml.IsEmptyElement)
			{
				while(this.Next(xml) && xml.NodeType != XmlNodeType.EndElement)
				{
					if(this.Ignore(xml, id))
						continue;

					scope.Item = count;
					var point = Point(xml);
					int item = this.Add(id, point, item: count++);
					object? value;

					if(node.IsChoice)
					{
						// 组件的标签同时表达集合项和分支，模型仍保留与 JSON 相同的两个逻辑层次。
						int branch = node.IndexOf(xml.Name);

						if(branch < 0)
						{
							this.Report(Factory.FormatUnknown(_map.Path(item)), _map.Locate(item));
							this.Skip(xml);
							continue;
						}

						var choice = this.Enter(node, item, names);
						int child = this.Select(choice, branch, point, point, xml.Name);

						this.XmlObject(xml, node.Members[branch].Target!, child, names, choice);
						value = this.Leave(choice);
					}
					else if(xml.Name == member.ItemName)
						value = this.XmlObject(xml, node, item, names);
					else
					{
						// 异名元素也占用原始下标，此后按全部子元素的顺序定位。
						_map.UseWildcard(id);
						this.Report(Factory.FormatUnknown(_map.Path(item)), _map.Locate(item));
						this.Skip(xml);
						continue;
					}

					if(value != null)
						items.Add(value);
				}
			}

			this.FinishCollection(scope, index, items, count);
		}

		private void XmlText(XmlReader xml, Scope scope, int index)
		{
			var member = scope.Node.Members[index];
			var point = Point(xml, true);
			bool body = member.Form == Form.Text;

			if(!body)
				this.CheckAttributes(xml, scope.Slots[index].Id);

			int length = 0;
			int limit = DefinitionScalar.GetLimit(member.Scalar!.Value);
			bool seen = false;
			bool overflow = false;
			bool valid = true;

			if(!xml.IsEmptyElement)
			{
				while(this.Next(xml) && xml.NodeType != XmlNodeType.EndElement)
				{
					if(xml.NodeType == XmlNodeType.Element)
					{
						valid = false;
						this.Skip(xml);
					}
					else if(!overflow && valid)
					{
						if(!seen)
						{
							point = Point(xml, xml.NodeType == XmlNodeType.CDATA);
							seen = true;
						}

						// CRLF 规范化后最短为原长的一半，最终长度仍由标量规则核对。
						overflow = !this.AppendText(xml, ref length, limit * 2);
					}
				}
			}

			int id = body ? this.Select(scope, index, point, point, member.Name) : scope.Slots[index].Id;

			if(body && !seen)
				_map.UseParent(id);

			if(!valid)
			{
				scope.Slots[index].State = State.Invalid;
				this.Report(Factory.FormatType(_map.Path(id)), _map.Locate(id));
			}
			else if(overflow)
			{
				scope.Slots[index].State = State.Invalid;
				this.Report(Factory.FormatTextLimit(_map.Path(id), limit), _map.Locate(id));
			}
			else
				this.Scalar(scope, index, length == 0 ? string.Empty : new string(_characters!, 0, length));
		}
		#endregion

		#region XML 辅助方法
		// 在本次读取内复用字符缓冲。正文、实体和 CDATA 先合并，避免为每个片段物化字符串。
		private bool AppendText(XmlReader xml, ref int length, int maximum)
		{
			_characters ??= ArrayPool<char>.Shared.Rent(1024);

			while(length <= maximum)
			{
				_cancellation.ThrowIfCancellationRequested();
				int remaining = _characters.Length - length;

				// ReadValueChunk 至少需要两个空位容纳一对代理项。刚好填满时先确认还有内容。
				if(remaining < 2)
				{
					var tail = _tail ??= new char[2];
					int extra = xml.ReadValueChunk(tail, 0, tail.Length);

					if(extra == 0)
						return true;

					if(length + extra > maximum)
						return false;

					var larger = ArrayPool<char>.Shared.Rent(_characters.Length * 2);
					_characters.AsSpan(0, length).CopyTo(larger);
					ArrayPool<char>.Shared.Return(_characters, true);
					_characters = larger;
					tail.AsSpan(0, extra).CopyTo(_characters.AsSpan(length));
					length += extra;
				}
				else
				{
					int count = xml.ReadValueChunk(_characters, length, Math.Min(remaining, maximum - length + 2));

					if(count == 0)
						return true;

					length += count;
				}
			}

			return false;
		}

		private static Anchor Point(XmlReader xml, bool approximate = false)
		{
			var info = (IXmlLineInfo)xml;
			return new Anchor(info.LineNumber, info.LinePosition, approximate: approximate);
		}

		private bool Next(XmlReader xml)
		{
			if(!xml.Read())
				return false;

			if(xml.NodeType == XmlNodeType.ProcessingInstruction)
				this.Stop(Factory.FormatSyntax(), Point(xml).At(""));

			if(xml.NodeType == XmlNodeType.Element)
			{
				this.CheckDepth(xml.Depth + 1, Point(xml));

				if(xml.NamespaceURI.Length > 0)
					this.Stop(Factory.FormatNamespace(""), Point(xml).At("", true));

				while(xml.MoveToNextAttribute())
				{
					if(xml.NamespaceURI.Length > 0)
						this.Stop(Factory.FormatNamespace(""), Point(xml).At("", true));
				}

				xml.MoveToElement();
			}

			return true;
		}

		private void CheckAttributes(XmlReader xml, int id)
		{
			while(xml.MoveToNextAttribute())
				this.Report(Factory.FormatUnknown(_map.Path(id)), _map.Locate(id, Point(xml), suffix: "/@" + xml.Name));

			xml.MoveToElement();
		}

		private bool Ignore(XmlReader xml, int id)
		{
			if(xml.NodeType == XmlNodeType.Element)
				return false;

			if(xml.NodeType is not (XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
				this.Report(Factory.FormatType(_map.Path(id)), _map.Locate(id, Point(xml)));

			return true;
		}

		private void Skip(XmlReader xml)
		{
			if(xml.IsEmptyElement)
				return;

			int depth = xml.Depth;

			while(this.Next(xml) && xml.Depth > depth)
			{
				// 深度、命名空间和处理指令的限制同样适用于未知节点。
			}
		}
		#endregion
	}
}
