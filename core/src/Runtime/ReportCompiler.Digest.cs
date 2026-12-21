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
using System.Collections.Immutable;
using System.Buffers.Binary;
using System.Security.Cryptography;

using Zongsoft.Common;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Runtime;

partial class ReportCompiler
{
	#region 固定依赖
	internal enum Kind : byte { Query = 1, Function = 2, Resource = 3 }

	internal sealed class Requirement(Kind kind, string id, int? revision, Checksum digest)
	{
		internal Kind Kind { get; } = kind;
		internal string Id { get; } = id;
		internal int? Revision { get; } = revision;
		internal Checksum Digest { get; } = digest;

		public override string ToString() => this.Revision.HasValue ? $"{this.Id}@{this.Revision}" : this.Id;
	}

	#endregion

	#region 使用关系
	/// <summary>依赖表按固定身份排序，使用关系按报表声明顺序保留。</summary>
	internal sealed class DependenciesUsed
	{
		private readonly Dictionary<(Kind, string, int?), Requirement> _entries = [];
		private readonly List<(string Name, Requirement Target)> _uses = [];

		internal bool Add(string name, Requirement target)
		{
			var key = (target.Kind, target.Id, target.Revision);
			if(!_entries.TryAdd(key, target) && _entries[key].Digest != target.Digest)
				return false;

			_uses.Add((name, target));
			return true;
		}

		internal Checksum Compute() => this.Compute(out _, out _);

		internal Checksum Compute(out ImmutableArray<Requirement> dependencies, out ImmutableArray<(string Name, Requirement Target)> uses)
		{
			dependencies = [.. _entries.Values.OrderBy(entry => entry.Kind).ThenBy(entry => entry.Id, StringComparer.Ordinal).ThenBy(entry => entry.Revision)];
			uses = [.. _uses];
			using var hash = new DigestWriter("Dependencies");
			hash.Number(dependencies.Length);

			foreach(var item in dependencies)
			{
				hash.Key(item);
				hash.Digest(item.Digest);
			}

			hash.Number(uses.Length);
			foreach(var (name, target) in uses)
			{
				if(target.Kind == Kind.Resource)
				{
					hash.Number(2);
					hash.Text("Resources");
				}
				else
					hash.Number(1);

				hash.Text(name);
				hash.Key(target);
			}

			return hash.Finish();
		}
	}

	#endregion

	#region 规范编码
	/// <summary>按版本 1 写入有长度界限的 UTF-8 文本和大端整数，不依赖区域设置或对象哈希。</summary>
	internal sealed class DigestWriter : IDisposable
	{
		#region 私有变量
		private static readonly UTF8Encoding _encoding = new(false, true);
		private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		#endregion

		#region 构造函数
		internal DigestWriter(string domain)
		{
			this.Text("Zongsoft.Reporting/" + domain);
			this.Number(1);
		}
		#endregion

		#region 写入方法
		internal void Byte(byte value) => _hash.AppendData([value]);
		internal void Number(int value)
		{
			Span<byte> bytes = stackalloc byte[4];
			BinaryPrimitives.WriteUInt32BigEndian(bytes, checked((uint)value));
			_hash.AppendData(bytes);
		}

		internal void Text(string value)
		{
			int length = _encoding.GetByteCount(value);
			this.Number(length);
			Span<byte> bytes = length <= 512 ? stackalloc byte[length] : new byte[length];
			_encoding.GetBytes(value, bytes);
			_hash.AppendData(bytes);
		}

		internal void Digest(Checksum value)
		{
			if(value.Name != "SHA256" || value.Value.Length != 32)
				throw new ArgumentException(Properties.Resources.Compilation_Digest_Message, nameof(value));

			_hash.AppendData(value.Value.Span);
		}

		internal void Key(Requirement item)
		{
			this.Byte((byte)item.Kind);
			this.Text(item.Id);
			this.Byte(item.Revision.HasValue ? (byte)1 : (byte)0);

			if(item.Revision.HasValue)
				this.Number(item.Revision.Value);
		}

		internal void Schema(ResultSchema schema, bool labels = true)
		{
			this.Number(schema.Fields.Length);
			foreach(var field in schema.Fields)
			{
				this.Text(field.Name);
				if(labels)
					this.Text(field.Label);

				this.Byte((byte)field.Type);
				this.Byte((byte)field.Role);
				this.Byte((byte)(field.Nullable ? 1 : 0));
				this.Byte(field.Precision ?? 0);
				this.Byte(field.Scale ?? 0);
			}
		}

		internal void Descriptor(QueryDescriptor descriptor)
		{
			this.Number(descriptor.Parameters.Length);
			foreach(var parameter in descriptor.Parameters)
				this.Parameter(parameter);

			this.Schema(descriptor.Schema);
		}

		internal void Parameter(QueryDescriptor.Parameter parameter)
		{
			this.Text(parameter.Name);
			this.Byte((byte)parameter.Type);
			this.Byte((byte)(parameter.Nullable ? 1 : 0));
			this.Byte((byte)(parameter.CanOmit ? 1 : 0));
			this.Number(parameter.Length ?? 0);
			this.Byte(parameter.Precision ?? 0);
			this.Byte(parameter.Scale ?? 0);
		}

		internal void Request(QueryRequest request)
		{
			switch(request)
			{
				case QueryRequest.TableOrView table:
					this.Byte(1);
					this.Text(table.Schema ?? string.Empty);
					this.Text(table.Name);
					break;
				case QueryRequest.Command command:
					this.Byte(2);
					this.Text(command.Name);
					this.Number(command.ResultIndex);
					break;
				case QueryRequest.Script script:
					this.Byte(3);
					this.Text(script.Language);
					this.Text(script.Text);
					break;
				default:
					throw new ArgumentException(nameof(request));
			}
		}

		internal Checksum Finish() => new("SHA256", _hash.GetHashAndReset());

		internal Checksum Content()
		{
			using var content = new DigestWriter("Content");
			content.Number(1);
			content.Text("contract");
			content.Digest(this.Finish());
			return content.Finish();
		}

		public void Dispose() => _hash.Dispose();
		#endregion
	}
	#endregion
}
