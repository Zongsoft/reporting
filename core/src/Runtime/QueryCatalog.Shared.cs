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

using Zongsoft.Common;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Data.Drivers;

namespace Zongsoft.Reporting.Runtime;

partial class QueryCatalog
{
	partial class Entry
	{
		internal SharedDatasetBinder? Binder { get; private init; }

		/// <summary>创建只授权指定共享修订的查询入口。</summary>
		/// <param name="shared">已核实的共享引用及修订。</param>
		/// <param name="source">与共享定义匹配的固定来源。</param>
		/// <param name="approvalId">受信范围内的唯一批准标识。</param>
		/// <param name="request">共享定义使用的完整请求。</param>
		/// <param name="binder">根据同一组批准资料编译的绑定器。</param>
		/// <param name="digest">宿主核实的完整共享原件与私有映射资料的 SHA256 摘要。</param>
		/// <returns>可装入受信查询目录的共享批准项。</returns>
		public static Entry ForShared(RevisionReference shared, Source source, string approvalId, QueryRequest request,
			SharedDatasetBinder binder, Checksum digest)
		{
			ArgumentNullException.ThrowIfNull(shared);
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			ArgumentNullException.ThrowIfNull(binder);

			if(source.Key.Reference != binder.Source || source.Driver != binder.Driver)
				throw new ArgumentException(Properties.Resources.Compilation_Contract_Message, nameof(source));
			if(request != binder.Request)
				throw new ArgumentException(Properties.Resources.Compilation_Contract_Message, nameof(request));

			return new(source, approvalId, request, binder.Descriptor, binder.GetDigest(digest), shared) { Binder = binder };
		}
	}
}
