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

using Zongsoft.Reporting.Rendering;

namespace Zongsoft.Reporting.Runtime;

/// <summary>提供渲染期间复核指定输出尝试所需的当前租约。</summary>
public interface IOutputRepository
{
	/// <summary>在受信作用域内复核当前报表查看权并读取租约。读取不会领取、续期或接管作业。</summary>
	/// <param name="request">限定工作区、运行、输出、快照、报表修订、格式及尝试序号的请求。</param>
	/// <param name="cancellation">取消操作的令牌。</param>
	/// <returns>与请求完全匹配的当前租约。无权访问、租约缺失、过期或请求不匹配时返回 <c>null</c>。</returns>
	/// <remarks>调用方仍须通过 <see cref="RenderRequest.Validate"/> 核对快照、原领取标识和租约有效期。</remarks>
	ValueTask<OutputLease?> GetLeaseAsync(RenderRequest request, CancellationToken cancellation = default);
}
