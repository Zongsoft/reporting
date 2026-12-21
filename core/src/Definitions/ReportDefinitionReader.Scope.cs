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

using System.Diagnostics;
using System.Collections;

using Node = Zongsoft.Reporting.Definitions.DefinitionContract.Node;
using Names = Zongsoft.Reporting.Definitions.DefinitionContract.Names;
using Member = Zongsoft.Reporting.Definitions.DefinitionContract.Member;
using Factory = Zongsoft.Reporting.Definitions.ReportDiagnostic.Factory;

namespace Zongsoft.Reporting.Definitions;

partial class ReportDefinitionReader
{
	private sealed partial class Context
	{
		#region 节点处理
		private Scope Enter(Node node, int id, Dictionary<string, int>? names = null)
		{
			if(_depth == _scopes.Count)
				_scopes.Add(new Scope());

			var scope = _scopes[_depth++];
			scope.Reset(node, id, names);
			return scope;
		}

		private object? Leave(Scope scope, Scope? parent = null)
		{
			_map.Close(scope.Id);

			if(scope.Node.IsChoice)
			{
				if(scope.Selected < 0 && scope.Valid)
					this.Report(Factory.FormatChoice(_map.Path(scope.Id)), _map.Locate(scope.Id, nearby: true));
			}
			else
			{
				for(int i = 0; i < scope.Node.Members.Length; i++)
				{
					scope.Current = i;
					scope.Item = -1;
					var member = scope.Node.Members[i];

					if(!member.Optional && scope.Slots[i].State == State.Missing)
						this.Report(Factory.FormatRequired(this.Path(scope.Id, member), member.Name), _map.Locate(scope.Id, nearby: true));
				}

				this.Check(scope);
			}

			// 根和集合项交给调用方。对象成员在子作用域清空前写入父节点的当前槽位。
			object? value = null;

			if(parent != null)
				this.Assign(parent, scope);
			else if(scope.Valid)
				value = this.Create(scope);

			Array.Clear(scope.Slots, 0, scope.Node.Members.Length);
			scope.Names = null;
			scope.Unknown?.Clear();
			_depth--;
			return value;
		}

		private void Assign(Scope parent, Scope child)
		{
			int index = parent.Current;
			ref var slot = ref parent.Slots[index];
			Debug.Assert(slot.State == State.Pending && parent.Node.Members[index].Target == child.Node);

			if(!child.Valid)
			{
				slot.State = State.Invalid;
				parent.Valid = false;
				return;
			}

			if(child.Node == DefinitionContract.Box)
			{
				parent.Box = new ComponentDefinition.Bounds(child.Number(Names.X), child.Number(Names.Y), child.Number(Names.Width), child.Number(Names.Height));
			}
			else if(child.Node == DefinitionContract.DefaultValue)
			{
				// 先保存已选分支和文字，等参数的 type 到齐后，再统一转换默认值。
				slot.Number = child.Selected;
				slot.Reference = child.Slots[child.Selected].Reference;
			}
			else
				slot.Reference = this.Create(child, parent.Node);

			slot.State = State.Valid;
		}

		private string Path(int parent, Member member)
		{
			var path = _map.Path(parent);
			return path.Length == 0 ? member.Path : member.Path.Length == 0 ? path : $"{path}.{member.Path}";
		}

		private int Select(Scope scope, int index, Anchor key, Anchor point, string name, bool attribute = false)
		{
			scope.Current = index < 0 ? int.MaxValue : index;
			scope.Item = -1;

			if(index < 0)
			{
				var suffix = _format == ReportDefinitionFormat.Json ? "/" + name.Replace("~", "~0").Replace("/", "~1") : (attribute ? "/@" : "/") + name;
				var location = _map.Locate(scope.Id, key, suffix: suffix);

				if(_format == ReportDefinitionFormat.Json && !(scope.Unknown ??= new(StringComparer.Ordinal)).TryAdd(name, location))
					this.Report(Factory.FormatDuplicate(_map.Path(scope.Id)), location, scope.Unknown[name]);
				else
					this.Report(Factory.FormatUnknown(_map.Path(scope.Id)), location);

				return -1;
			}

			var member = scope.Node.Members[index];
			ref var slot = ref scope.Slots[index];

			if(slot.State != State.Missing)
			{
				_map.MarkAmbiguous(slot.Id);
				slot.State = State.Invalid;
				this.Report(Factory.FormatDuplicate(_map.Path(slot.Id), member.Name), _map.Locate(slot.Id, key), _map.Locate(slot.Id, slot.Key));
				return -1;
			}

			int id = this.Add(scope.Id, point, member);
			slot = new Slot { Id = id, Key = key, State = State.Pending };

			if(scope.Node.IsChoice)
			{
				if(scope.Selected >= 0)
				{
					ref var first = ref scope.Slots[scope.Selected];
					_map.MarkAmbiguous(first.Id);
					_map.MarkAmbiguous(id);
					slot.State = State.Invalid;
					var path = _map.Path(scope.Id);
					this.Report(Factory.FormatChoice(path, path), _map.Locate(id, key), _map.Locate(first.Id, first.Key));
					return -1;
				}

				scope.Selected = index;
			}
			else if(_format == ReportDefinitionFormat.Xml && !attribute)
			{
				if(index < scope.Last)
					this.Report(Factory.FormatOrder(_map.Path(id), member.Name), _map.Locate(id, key));
				else
					scope.Last = index;
			}

			return id;
		}

		private void Scalar(Scope scope, int index, string text)
		{
			ref var slot = ref scope.Slots[index];
			var kind = scope.Node.Members[index].Scalar!.Value;

			if(DefinitionScalar.TryParse(kind, text, out var value, out var error))
			{
				slot.Reference = value.Reference;
				slot.Number = value.Number;
				slot.State = State.Valid;
			}
			else
			{
				slot.State = State.Invalid;
				this.Report(Factory.FormatScalar(_map.Path(slot.Id), kind, error), _map.Locate(slot.Id));
			}
		}

		private void FinishCollection(Scope scope, int index, IList items, int count)
		{
			ref var slot = ref scope.Slots[index];
			var member = scope.Node.Members[index];
			_map.Close(slot.Id);

			if(count == 0 && !member.Optional)
			{
				slot.State = State.Invalid;
				this.Report(Factory.FormatEmptyCollection(_map.Path(slot.Id), member.Name), _map.Locate(slot.Id));
				return;
			}

			if(items.Count != count)
			{
				slot.State = State.Invalid;
				scope.Valid = false;
				return;
			}

			slot.Reference = items;
			slot.State = State.Valid;
		}
		#endregion

		#region 嵌套类型
		private enum State : byte { Missing, Pending, Valid, Invalid }

		private struct Slot
		{
			public State State;
			public Anchor Key;
			public int Id;
			public object? Reference;
			public int Number;
		}

		private sealed class Scope
		{
			#region 成员字段
			public Node Node = null!;
			public Slot[] Slots = [];
			public Dictionary<string, int>? Names;
			public Dictionary<string, Location>? Unknown;
			public ComponentDefinition.Bounds Box;
			public int Id;
			public int Last;
			public int Current;
			public int Item;
			public int Selected;
			public bool Valid;
			#endregion

			#region 公共方法
			public void Reset(Node node, int id, Dictionary<string, int>? names)
			{
				this.Node = node;
				this.Id = id;
				this.Names = names;
				this.Box = default;
				this.Valid = true;
				this.Last = this.Current = this.Item = this.Selected = -1;

				if(this.Slots.Length < node.Members.Length)
					this.Slots = new Slot[node.Members.Length];
			}

			public ref Slot Get(string name)
			{
				int index = this.Node.IndexOf(name);
				Debug.Assert(index >= 0, $"{this.Node.Name}.{name}");
				return ref this.Slots[index];
			}

			public bool Has(string name) => this.Get(name).State == State.Valid;
			public string Text(string name) => this.Value<string>(name);

			public int Number(string name)
			{
				ref var slot = ref this.Get(name);
				Debug.Assert(slot.State == State.Valid && slot.Reference == null && this.Node.Members[this.Node.IndexOf(name)].Scalar.HasValue, $"{this.Node.Name}.{name}");
				return slot.Number;
			}

			public int? Optional(string name) => this.Has(name) ? this.Number(name) : null;

			public T Value<T>(string name) where T : class
			{
				ref var slot = ref this.Get(name);
				Debug.Assert(slot.State == State.Valid && slot.Reference is T, $"{this.Node.Name}.{name}");
				return (T)slot.Reference!;
			}

			public T? Optional<T>(string name) where T : class => (T?)this.Get(name).Reference;
			#endregion
		}
		#endregion
	}
}
