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
using System.Xml.Linq;
using System.Xml.Schema;
using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Zongsoft.Common;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data.Http;

partial class HttpQueryDriver
{
	/// <summary>受信应用从 HTTP 查询定义文件中装配的一条不可变命令。</summary>
	public sealed class Mapping
	{
		#region 常量定义
		private const int MAXIMUM_FILE_SIZE = 512 * 1024;
		private static readonly XNamespace _namespace = "http://schemas.zongsoft.com/reporting/http";
		private static readonly XmlSchemaSet _schemas = LoadSchema();
		#endregion

		#region 构造函数
		private Mapping(string container, XElement command, Checksum digest)
		{
			this.Digest = digest;
			this.Namespace = container;
			this.Name = Attribute(command, "name");
			this.QualifiedName = Zongsoft.Data.DataUtility.Qualify(this.Name, container);
			_ = new QueryRequest.Command(this.QualifiedName);

			var request = command.Element(_namespace + "request")!;
			var response = command.Element(_namespace + "response")!;
			var pagination = command.Element(_namespace + "pagination")!;
			var consistency = command.Element(_namespace + "consistency")!;
			var limits = command.Element(_namespace + "limits");
			var columns = response.Elements(_namespace + "column").ToArray();
			var parameters = command.Elements(_namespace + "parameter").Select(item => new QueryDescriptor.Parameter(
				Attribute(item, "name"), TypeOf(item), (bool)item.Attribute("nullable")!, (bool)item.Attribute("canOmit")!,
				(int?)item.Attribute("length"), Number(item, "precision"), Number(item, "scale"))).ToArray();

			if(columns.Length > 128 || parameters.Length > 64)
				throw Invalid(command);

			this.Descriptor = new(parameters, new(columns.Select(item => new ResultField(Attribute(item, "name"), Attribute(item, "label"),
				TypeOf(item), (bool)item.Attribute("nullable")!, Enum.Parse<FieldRole>(Attribute(item, "role"), true),
				Number(item, "precision"), Number(item, "scale")))));
			this.Cursor = Attribute(pagination, "type") == "cursor";
			this.Size = (int)pagination.Attribute("size")!;
			this.MaxPages = Math.Min((int?)limits?.Attribute("maxPages") ?? 1024, 1024);
			this.MaxRequests = Math.Min((int?)limits?.Attribute("maxRequests") ?? 1024, 1024);
			this.Fixed = Attribute(consistency, "mode") == "fixed";

			if(this.Size > 10_000)
				throw Invalid(pagination);

			// 只允许已约定的版本头，不能把任意响应头转发给下一页。
			if(this.Fixed ? (string?)consistency.Attribute("requestHeader") != VERSION_HEADER ||
				(string?)consistency.Attribute("responseHeader") != VERSION_HEADER :
				consistency.Attribute("requestHeader") != null || consistency.Attribute("responseHeader") != null)
				throw Invalid(consistency);

			this.Path = Attribute(request, "path");
			if(this.Path.Length > 1024 || this.Path.Split('/').Any(part => part is "" or "." or ".." ||
				part.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '~'))))
				throw Invalid(request);

			this.Query = GetQuery(request, parameters);
			this.Headers = GetHeaders(request);
			this.Root = new Node();
			this.Row = new Node();
			this.Root.Add(response, "records", Node.Value.Records);

			if(this.Cursor)
			{
				this.Root.Add(response, "/last", Node.Value.Last);
				this.Root.Add(response, "/next", Node.Value.Next);
			}

			foreach(var check in response.Elements(_namespace + "check"))
			{
				if(this.CheckSite || Attribute(check, "context") != "siteId" || Attribute(check, "wireType") != "uint32")
					throw Invalid(check);

				this.CheckSite = true;
				this.Row.Add(check, "path", Node.Value.Site);
			}

			var keys = new Dictionary<string, int>(StringComparer.Ordinal);

			for(int i = 0; i < columns.Length; i++)
			{
				var column = columns[i];
				var field = this.Descriptor.Schema.Fields[i];
				var wire = (string?)column.Attribute("wireType");

				if(wire != null && field.Type != FieldType.Int64)
					throw Invalid(column);
				if(field.Type == FieldType.Int64 && !field.Nullable)
					keys.Add(field.Name, i);

				this.Row.Add(column, "path", Node.Value.Column, i, wire);
			}

			var order = ImmutableArray.CreateBuilder<int>();

			foreach(var member in response.Element(_namespace + "key")!.Elements(_namespace + "member"))
			{
				if(!keys.Remove(Attribute(member, "name"), out var index))
					throw Invalid(member);

				order.Add(index);
			}

			this.Order = order.DrainToImmutable();
		}
		#endregion

		#region 公共属性
		/// <summary>获取命令所属的容器名称。</summary>
		public string Namespace { get; }
		/// <summary>获取命令名称。</summary>
		public string Name { get; }
		/// <summary>获取用作报表命名查询的完整限定名。</summary>
		public string QualifiedName { get; }
		/// <summary>获取命令的逻辑参数和返回结构。</summary>
		public QueryDescriptor Descriptor { get; }

		public override string ToString() => this.QualifiedName;
		#endregion

		#region 内部属性
		internal Checksum Digest { get; }
		internal string Path { get; }
		internal ImmutableArray<(string Name, string? Value, int Index)> Query { get; }
		internal ImmutableArray<(string Name, string Value)> Headers { get; }
		internal bool Fixed { get; }
		internal bool CheckSite { get; }
		internal bool Cursor { get; }
		internal int Size { get; }
		internal int MaxPages { get; }
		internal int MaxRequests { get; }
		internal ImmutableArray<int> Order { get; }
		internal Node Root { get; }
		internal Node Row { get; }
		#endregion

		#region 加载方法
		/// <summary>读取并验证一份受信的 HTTP 查询定义，不关闭调用方的流。</summary>
		/// <param name="input">以当前位置为起点的完整 .httpx 文档。</param>
		/// <returns>按文件顺序冻结的命令集合。</returns>
		public static Collection Load(Stream input)
		{
			ArgumentNullException.ThrowIfNull(input);
			using var buffer = new MemoryStream();
			Span<byte> block = stackalloc byte[4096];
			int count;

			while((count = input.Read(block)) != 0)
			{
				if(buffer.Length + count > MAXIMUM_FILE_SIZE)
					throw new InvalidDataException(Properties.Resources.Http_Limit_Message);

				buffer.Write(block[..count]);
			}

			var digest = Checksum.Compute("SHA256", buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
			buffer.Position = 0;
			var settings = new XmlReaderSettings
			{
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null,
				MaxCharactersInDocument = MAXIMUM_FILE_SIZE,
				ValidationType = ValidationType.Schema,
				ValidationFlags = XmlSchemaValidationFlags.None,
				Schemas = _schemas,
			};

			try
			{
				using var reader = XmlReader.Create(buffer, settings);
				var root = XElement.Load(reader, LoadOptions.SetLineInfo);

				if(root.Name != _namespace + "schema" || root.DescendantsAndSelf().Any(item => item.Name.Namespace != _namespace ||
					item.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name.Namespace != XNamespace.None)))
					throw Invalid(root);

				var mappings = ImmutableArray.CreateBuilder<Mapping>();
				var names = new HashSet<string>(StringComparer.Ordinal);

				foreach(var container in root.Elements())
				{
					foreach(var command in container.Elements())
					{
						var mapping = new Mapping(Attribute(container, "name"), command, digest);

						if(!names.Add(mapping.QualifiedName) || mappings.Count >= 128)
							throw Invalid(command);

						mappings.Add(mapping);
					}
				}

				return new(mappings.DrainToImmutable());
			}
			catch(XmlException error)
			{
				throw Invalid(error.LineNumber, error.LinePosition);
			}
			catch(XmlSchemaException error)
			{
				throw Invalid(error.LineNumber, error.LinePosition);
			}
			catch(Exception error) when(error is ArgumentException or OverflowException or FormatException)
			{
				throw Invalid(0, 0);
			}
		}

		private static XmlSchemaSet LoadSchema()
		{
			using var stream = typeof(Mapping).Assembly.GetManifestResourceStream("httpx.xsd")!;
			using var reader = XmlReader.Create(stream, new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit });
			var schemas = new XmlSchemaSet { XmlResolver = null };
			schemas.Add(_namespace.NamespaceName, reader);
			schemas.Compile();
			return schemas;
		}

		private static InvalidDataException Invalid(IXmlLineInfo location) => Invalid(location.LineNumber, location.LinePosition);
		private static InvalidDataException Invalid(int line, int column) => new(string.Format(Properties.Resources.Http_Mapping_Message, line, column));
		private static string Attribute(XElement element, string name) => (string?)element.Attribute(name) ?? throw Invalid(element);
		private static FieldType TypeOf(XElement element) => Enum.Parse<FieldType>(Attribute(element, "type"), true);
		private static byte? Number(XElement element, string name) => checked((byte?)(int?)element.Attribute(name));
		#endregion

		#region 请求装配
		private static ImmutableArray<(string, string?, int)> GetQuery(XElement request, QueryDescriptor.Parameter[] parameters)
		{
			var result = ImmutableArray.CreateBuilder<(string, string?, int)>();
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "page", "cursor", "size" };
			var positions = new Dictionary<string, int>(StringComparer.Ordinal);

			for(int i = 0; i < parameters.Length; i++)
				positions.Add(parameters[i].Name, i);

			foreach(var item in request.Elements(_namespace + "query"))
			{
				var name = Attribute(item, "name");
				var value = (string?)item.Attribute("value");
				var parameter = (string?)item.Attribute("parameter");
				int index = -1;

				if(!names.Add(name) || (value == null) == (parameter == null) || value?.Length > 2048 || result.Count >= 128)
					throw Invalid(item);
				if(parameter != null && (!positions.Remove(parameter, out index) || parameters[index].Nullable))
					throw Invalid(item);

				result.Add((name, value, index));
			}

			if(positions.Count != 0)
				throw Invalid(request);

			return result.DrainToImmutable();
		}

		private static ImmutableArray<(string, string)> GetHeaders(XElement request)
		{
			var result = ImmutableArray.CreateBuilder<(string, string)>();
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			foreach(var item in request.Elements(_namespace + "header"))
			{
				var name = Attribute(item, "name");
				var value = Attribute(item, "value");

				if(!names.Add(name) || name is not ("X-Data-Schema" or "X-Json-Behaviors") || value.Length > 1024 ||
					value.Any(c => !char.IsAscii(c) || char.IsControl(c)))
					throw Invalid(item);

				result.Add((name, value));
			}

			return result.DrainToImmutable();
		}
		#endregion

		#region 嵌套类型
		internal sealed class Node
		{
			internal enum Value { Object, Records, Column, Site, Next, Last }
			private readonly Dictionary<string, Node> _children = new(StringComparer.Ordinal);

			internal Value Kind { get; private set; }
			internal int Index { get; private set; }
			internal string? Wire { get; private set; }
			internal IEnumerable<Node> Children => _children.Values;

			internal Node Select(string name) => _children.TryGetValue(name, out var node) ? node :
				throw new InvalidDataException(Properties.Resources.Http_Record_Message);

			internal void Add(XElement item, string key, Value kind, int index = -1, string? wire = null)
			{
				var path = key.StartsWith('/') ? key : Attribute(item, key);
				var node = this;

				if(path.Length != 0)
				{
					if(!path.StartsWith('/') || path.Length > 1024)
						throw Invalid(item);

					var segments = path[1..].Split('/');
					if(segments.Length > 16)
						throw Invalid(item);

					foreach(var segment in segments)
					{
						if(node.Kind != Value.Object || segment is "" or "*" || segment.Length > 128)
							throw Invalid(item);

						for(int i = 0; i < segment.Length; i++)
						{
							if(segment[i] == '~' && (++i == segment.Length || segment[i] is not ('0' or '1')))
								throw Invalid(item);
						}

						var name = segment.Replace("~1", "/").Replace("~0", "~");
						if(!node._children.TryGetValue(name, out var next))
							node._children.Add(name, next = new());

						node = next;
					}
				}
				else if(kind != Value.Records)
					throw Invalid(item);

				if(node.Kind != Value.Object || node._children.Count != 0)
					throw Invalid(item);

				node.Kind = kind;
				node.Index = index;
				node.Wire = wire;
			}
		}

		/// <summary>一份已完整验证的命令集合，限定名区分大小写。</summary>
		public sealed class Collection : IReadOnlyList<Mapping>
		{
			private readonly ImmutableArray<Mapping> _items;
			private readonly Dictionary<string, Mapping> _names;

			internal Collection(ImmutableArray<Mapping> items)
			{
				_items = items;
				_names = items.ToDictionary(item => item.QualifiedName, StringComparer.Ordinal);
			}

			/// <summary>获取命令数量。</summary>
			public int Count => _items.Length;
			/// <summary>按声明位置取得命令。</summary>
			public Mapping this[int index] => _items[index];
			/// <summary>按完整限定名取得命令。</summary>
			public Mapping this[string qualifiedName] => _names[qualifiedName];

			/// <summary>尝试查找指定限定名的命令。</summary>
			/// <param name="qualifiedName">完整命令名。</param>
			/// <param name="mapping">命中时为对应的命令。</param>
			/// <returns>命令存在时返回真。</returns>
			public bool TryGetValue(string qualifiedName, [NotNullWhen(true)] out Mapping? mapping) => _names.TryGetValue(qualifiedName, out mapping);
			/// <inheritdoc/>
			public IEnumerator<Mapping> GetEnumerator() => ((IEnumerable<Mapping>)_items).GetEnumerator();
			IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
		}
		#endregion
	}
}
