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

namespace Zongsoft.Reporting.Architecture.Tests;

public class ArchitectureTests
{
	[Fact]
	public void SharedContractsBelongToOneAssembly()
	{
		var assembly = typeof(Module).Assembly;
		Assert.Equal("Zongsoft.Reporting", assembly.GetName().Name);
		Assert.Same(assembly, typeof(Definitions.DatasetDefinition).Assembly);
		Assert.Same(assembly, typeof(Data.IDataSourceRepository).Assembly);
		Assert.Same(assembly, typeof(Runtime.SnapshotManifest).Assembly);
		Assert.Same(assembly, typeof(Subscriptions.Scheduling.SubscriptionTask).Assembly);
		Assert.Same(assembly, typeof(Rendering.ReportRenderer).Assembly);
		Assert.DoesNotContain(assembly.GetReferencedAssemblies(), a =>
			a.Name is "Zongsoft.Data" or "Zongsoft.Web" ||
			a.Name!.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) ||
			a.Name.StartsWith("Zongsoft.Reporting.", StringComparison.Ordinal));
	}
}
