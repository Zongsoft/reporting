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

using System.Globalization;

using Zongsoft.Common;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;

namespace Zongsoft.Reporting.Data.Drivers;

partial class SharedDatasetBinder
{
	// 外层批准已固定来源、完整请求、共享修订和公开描述。此处按目标顺序追加实际使用的绑定依据。
	internal Checksum GetDigest(Checksum digest)
	{
		using var hash = new ReportCompiler.DigestWriter("SharedDataset");
		hash.Digest(digest);
		hash.Descriptor(this.Target);
		hash.Number(_slots.Length);

		foreach(var slot in _slots)
		{
			hash.Byte((byte)slot.Kind);

			switch(slot.Kind)
			{
				case Kind.Input:
					hash.Text(this.Descriptor.Parameters[slot.Index].Name);
					break;
				case Kind.Host:
					var rule = this.Rules[slot.Index];
					hash.Text(rule.Key);
					hash.Number(rule.Revision);
					hash.Parameter(rule.Output);
					break;
				case Kind.Constant:
					var constant = slot.Constant!;
					hash.Byte(constant.Value == null ? (byte)0 : (byte)1);

					if(constant.Value != null)
					{
						// 未限定精度的命令可以接受超过定义文件精度上限的 CLR 十进制值。
						if(constant.Value is decimal number)
							hash.Text(number.ToString(CultureInfo.InvariantCulture));
						else if(DefinitionScalar.TryFormatLiteral(constant.Parameter.Type, constant.Value, out var text, out _))
							hash.Text(text);
						else
							throw new InvalidOperationException(Properties.Resources.Query_InvalidTarget_Message);
					}

					break;
			}
		}

		return hash.Finish();
	}
}
