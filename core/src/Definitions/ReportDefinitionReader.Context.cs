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

using System.Text.Unicode;
using System.Diagnostics.CodeAnalysis;

using Kind = Zongsoft.Reporting.Definitions.DefinitionScalar.Kind;
using Names = Zongsoft.Reporting.Definitions.DefinitionContract.Names;
using Member = Zongsoft.Reporting.Definitions.DefinitionContract.Member;
using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionReader
{
	private sealed partial class Context
	{
		#region 私有变量
		private readonly CancellationToken _cancellation;
		private readonly List<Scope> _scopes = [];
		private readonly List<(Issue Issue, int[] Order)> _issues = [];
		private SourceMap _map = null!;
		private ReportDefinitionFormat? _format;
		private Version? _version;
		private int _depth;
		private int _nodes;
		#endregion

		#region 构造函数
		public Context(CancellationToken cancellation) => _cancellation = cancellation;
		#endregion

		#region 读取文档
		public Result Read(byte[] input, int length, ReportDefinitionFormat? format)
		{
			var data = input.AsSpan(0, length);
			int start = data.StartsWith("\uFEFF"u8) ? 3 : 0;
			var content = data[start..];

			if(!Utf8.IsValid(content) || content.StartsWith([(byte)0, (byte)0, (byte)0xFE, (byte)0xFF]))
				return new Result(Factory.FormatEncoding());

			int first = content.IndexOfAnyExcept(" \t\r\n"u8);

			if(first < 0)
				return new Result(Factory.FormatSyntax());

			_format = (char)content[first] switch
			{
				'<' => ReportDefinitionFormat.Xml,
				'{' or '[' or '"' or '-' or 't' or 'f' or 'n' or >= '0' and <= '9' => ReportDefinitionFormat.Json,
				_ => null,
			};

			if(_format == null)
				return new Result(Factory.FormatSyntax());

			if(format != null && _format != format)
				return new Result(null, _format, null, null, [new Issue(Factory.FormatMismatch())]);

			_map = new SourceMap(_format == ReportDefinitionFormat.Xml);
			ReportDefinition? definition = null;

			try
			{
				definition = _format == ReportDefinitionFormat.Json ? this.ReadJson(content, start) : this.ReadXml(input, start, length - start);
			}
			catch(StopException)
			{
				// 已捕获的诊断仍可定位。中途停止时不公开未闭合的索引。
				return new Result(null, _format, _version, null, this.Issues());
			}

			_cancellation.ThrowIfCancellationRequested();
			return new Result(_issues.Count == 0 ? definition : null, _format, _version, _map, this.Issues());
		}

		private void CheckHeader(Header header, Anchor root)
		{
			if(header.First == null || header.Legacy)
				this.Stop(Factory.FormatVersionMissing(), root.At(_format == ReportDefinitionFormat.Json ? "" : "/report", true));

			if(!DefinitionScalar.TryParse(Kind.Version, header.Text ?? "", out var value, out _))
				this.Stop(Factory.FormatVersionInvalid(), header.Value);

			_version = (Version)value.Reference!;

			if(_version != ReportDefinition.CurrentVersion)
				this.Stop(Factory.FormatVersionUnsupported(_version, ReportDefinition.CurrentVersion), header.Value);
		}

		private void VersionMember(ref Header header, string name, Anchor key, Anchor point, string? text)
		{
			bool legacy = name != Names.Version;
			var path = (_format == ReportDefinitionFormat.Json ? "/" : "/report/@") + name;
			var location = key.At(path);

			if(header.First.HasValue)
			{
				if(header.Legacy != legacy)
					this.Stop(Factory.FormatVersionConflict(), location, header.First);

				this.Stop(Factory.FormatDuplicate(nameof(ReportDefinition.Version), name), location, header.First);
			}

			header = new Header { First = location, Legacy = legacy, Value = point.At(path), Text = text };
		}
		#endregion

		#region 读取限制
		private int Add(int parent, Anchor point, Member? member = null, int item = -1)
		{
			_cancellation.ThrowIfCancellationRequested();

			if(item >= DefinitionContract.MAXIMUM_ITEMS)
				this.Stop(Factory.FormatCollectionLimit(_map.Path(parent), DefinitionContract.MAXIMUM_ITEMS), _map.Locate(parent, point));

			if(member?.Scalar == null && ++_nodes > DefinitionContract.MAXIMUM_NODES)
				this.Stop(Factory.FormatNodeLimit(_map.Path(parent), DefinitionContract.MAXIMUM_NODES), _map.Locate(parent, point));

			return _map.Add(parent, point, member, item);
		}

		private void CheckDepth(int depth, Anchor point)
		{
			_cancellation.ThrowIfCancellationRequested();

			if(depth > DefinitionContract.MAXIMUM_DEPTH)
				this.Stop(Factory.FormatDepthLimit("", DefinitionContract.MAXIMUM_DEPTH), point.At("", true));
		}
		#endregion

		#region 诊断处理
		private Issue[] Issues() => _issues.Count == 0 ? [] : _issues.OrderBy(item => item.Order, OrderComparer.Instance).Select(item => item.Issue).ToArray();

		private void Report(ReportDiagnostic diagnostic, Location? primary, Location? related = null)
		{
			if(_issues.Count == DefinitionContract.MAXIMUM_DIAGNOSTICS - 1)
				this.Stop(Factory.FormatIncomplete());

			if(_depth > 0)
				_scopes[_depth - 1].Valid = false;

			// 只为错误记录排序依据。结构诊断按契约和原始项号，构造诊断保持完成顺序。
			int[] order = diagnostic.Stage == ReportDiagnosticStage.Format ? new int[1 + _depth * 2] : [1];

			if(order.Length > 1)
			{
				for(int i = 0; i < _depth; i++)
				{
					order[i * 2 + 1] = _scopes[i].Current;
					order[i * 2 + 2] = _scopes[i].Item;
				}
			}

			_issues.Add((new Issue(diagnostic, primary, related), order));
		}

		[DoesNotReturn]
		private void Stop(ReportDiagnostic diagnostic, Location? primary = null, Location? related = null)
		{
			if(_issues.Count == DefinitionContract.MAXIMUM_DIAGNOSTICS - 1)
				_issues.Add((new Issue(Factory.FormatIncomplete()), [2]));
			else
				_issues.Add((new Issue(diagnostic, primary, related), [2]));

			throw new StopException();
		}
		#endregion

		#region 嵌套类型
		private struct Header
		{
			public Location? First;
			public Location Value;
			public string? Text;
			public bool Legacy;
		}

		private sealed class StopException : Exception { }

		private sealed class OrderComparer : IComparer<int[]>
		{
			public static readonly OrderComparer Instance = new();
			public int Compare(int[]? x, int[]? y) => x.AsSpan().SequenceCompareTo(y);
		}
		#endregion
	}
}
