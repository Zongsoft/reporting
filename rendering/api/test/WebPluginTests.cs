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

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

using Zongsoft.Reporting.Rendering.Web.Controllers;
namespace Zongsoft.Reporting.Rendering.Web.Tests;

public class WebPluginTests
{
	[Fact]
	public void EntryPointRequiresAuthenticationAndStaysWithinModule()
	{
		var controller = typeof(RenderingControllerBase);
		Assert.True(controller.IsAbstract);
		Assert.True(controller.IsDefined(typeof(ApiControllerAttribute), true));
		Assert.True(controller.IsDefined(typeof(AuthorizeAttribute), true));
		Assert.DoesNotContain(controller.Assembly.GetReferencedAssemblies(),
			name => name.Name is "Zongsoft.Reporting.Storages" or "Zongsoft.Data");
	}
}
