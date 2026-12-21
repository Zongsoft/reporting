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
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Runtime;
using Zongsoft.Reporting.Definitions;
using Zongsoft.Reporting.Tests.Definitions;

namespace Zongsoft.Reporting.Tests.Runtime;

public class CompilerDependencyTests
{
	[Fact]
	public void MatchesPublishedDigestVectors()
	{
		var used = new ReportCompiler.DependenciesUsed();
		Assert.Equal("BD81BE427987912D531169335A61EFD4BF2EEE993CC1A9D6DB5D1925027D5E72", System.Convert.ToHexString(used.Compute().Value.Span));
		used.Add("targets", new(ReportCompiler.Kind.Query, "S42", null, Checksum.Compute("SHA256", "abc"u8)));
		used.Add("total", new(ReportCompiler.Kind.Function, "sales/合计", 3, Checksum.Compute("SHA256", "xyz"u8)));
		Assert.Equal("352232D2383E0306F3990E0E91FD9C936997DF3E74FF8F1B2239C0556FE41D70", System.Convert.ToHexString(used.Compute().Value.Span));
	}

	[Fact]
	public void TracksEachUseIndependentlyOfDependencyOrder()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportSamples.Create();
		var a = Shared("sales", "S1");
		var b = Shared("budget", "B2");
		var entries = new[] { b, a };
		var dependencies = new ReportCompiler.Dependencies(entries);
		entries[0] = a;
		builder.Datasets.Add(Dataset("a", "sales"));
		builder.Datasets.Add(Dataset("b", "budget"));
		builder.Datasets.Add(Dataset("c", "sales"));
		var definition = builder.Build();
		var plan = ReportCompiler.Compile(definition, dependencies, token).Plan!;
		Assert.Equal(["S1", "B2"], plan.Queries.Select(item => item.Id));
		Assert.Equal([0, 1, 0], plan.Datasets.Select(item => item.Query));
		Assert.Equal(plan.DependencyDigest, ReportCompiler.Compile(definition, new([a, Shared("unused", "U3"), b]), token).Plan!.DependencyDigest);
		builder.Datasets[0] = Dataset("a", "budget");
		builder.Datasets[1] = Dataset("b", "sales");
		Assert.NotEqual(plan.DependencyDigest, ReportCompiler.Compile(builder.Build(), dependencies, token).Plan!.DependencyDigest);

		builder.Datasets[1] = Dataset("b", "sales", 2);
		var error = Assert.Single(ReportCompiler.Compile(builder.Build(), dependencies, token).Diagnostics);
		Assert.Equal(ReportDiagnostic.Codes.Compilation.Revision, error.Code);
		Assert.Equal("Datasets[1].Binding.Revision", error.Path);

		static DatasetDefinition Dataset(string name, string reference, int revision = 1) =>
			new(name, new DatasetBinding.Shared(reference, revision), ReportSamples.Schema);
		static ReportCompiler.Dependencies.Query Shared(string name, string id) =>
			new(id, new([], ReportSamples.Schema), Checksum.Compute("SHA256", "approved"u8), new(name, 1));
	}

	[Fact]
	public void BindsOnlyReferencedResourcesAndRejectsWrongContent()
	{
		var token = TestContext.Current.CancellationToken;
		var builder = ReportSamples.Create();
		builder.Resources.Add(new("logo", "image/png", new("assets/brand", 1)));
		builder.Resources.Add(new("unused", "image/png", new("assets/unused", 1)));
		builder.ReportHeader = new(20, [new ComponentDefinition.Image("icon", new(0, 0, 10, 10), "logo", "Logo")]);
		var report = builder.Build();
		var digest = Checksum.Compute("SHA256", "image"u8);
		var logo = new ReportCompiler.Dependencies.Resource(report.Resources[0], digest);
		var changed = new ReportCompiler.Dependencies.Resource(report.Resources[0], Checksum.Compute("SHA256", "changed"u8));
		var wrong = new ReportCompiler.Dependencies.Resource(new("logo", "image/png", new("assets/brand", 2)), digest);

		Assert.Throws<ArgumentException>("Resources[1].Name", () => new ReportCompiler.Dependencies(resources: [logo, changed]));
		Assert.Throws<ArgumentException>(() => new ReportCompiler.Dependencies.Resource(report.Resources[0], default));
		Assert.Equal("Resources[0].Name", Assert.Single(Compile().Diagnostics).Path);
		Assert.Equal("Resources[0].Asset.Revision", Assert.Single(Compile(wrong).Diagnostics).Path);
		Assert.NotEqual(Compile(logo).Plan!.DependencyDigest, Compile(changed).Plan!.DependencyDigest);
		Assert.Equal(0, Assert.Single(Compile(logo).Plan!.Components).Resource);

		ReportCompiler.Result Compile(params ReportCompiler.Dependencies.Resource[] resources) =>
			ReportCompiler.Compile(report, new(resources: resources), token);
	}

	[Fact]
	public void ResolvesOnlyTheApprovedFunctionRevision()
	{
		var function = ReportCompiler.Dependencies.Function.Compare;
		var dependencies = new ReportCompiler.Dependencies(functions: [function]);
		Assert.True(dependencies.TryGetFunction(new("builtin/compare", 1), out var found));
		Assert.Same(function, found);
		Assert.False(dependencies.TryGetFunction(new("builtin/compare", 2), out _));
		Assert.False(dependencies.TryGetFunction(new("builtin/Compare", 1), out _));
		Assert.Throws<ArgumentException>("Functions[1].Reference", () => new ReportCompiler.Dependencies(functions: [function, function]));
		Assert.All(function.Inputs, input => Assert.True(input.Accepts(ReportSamples.Schema)));
		var builder = ReportSamples.Create();
		builder.Datasets.Add(new("data", new DatasetBinding.Supplied("slot"), ReportSamples.Schema));
		var item = function.CreateCalculation("check", "data", "data");
		builder.Calculations.Add(new(item.Name, new(function.Reference, 2), item.Inputs, item.Keys, item.Measures, item.Schema));
		var error = Assert.Single(ReportCompiler.Compile(builder.Build(), dependencies, TestContext.Current.CancellationToken).Diagnostics);
		Assert.Equal("Calculations[0].Function.Revision", error.Path);
		Assert.Equal(ReportDiagnosticStage.Compilation, error.Stage);
	}
}
