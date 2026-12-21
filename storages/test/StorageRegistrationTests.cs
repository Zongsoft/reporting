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

using System.Security.Claims;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Zongsoft.Data.SQLite.Configuration;
using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Catalogs;

namespace Zongsoft.Reporting.Storages.Tests;

public class StorageRegistrationTests
{
	[Fact]
	public void DefaultSqlitePathIsIndependentOfTheHostWorkingDirectory()
	{
		var connection = StorageRegistration.GetConnection("SQLite", null);
		var file = connection.Split(';')[0]["Database=".Length..];
		Assert.True(Path.IsPathFullyQualified(file));
		Assert.Equal("reporting.db", Path.GetFileName(file));
		Assert.Contains("Mode=ReadWrite", connection);
		Assert.Contains("ForeignKeys=true", connection);
		Assert.True(SQLiteConnectionSettingsDriver.Instance.GetSettings("Reporting", connection).GetOptions().ForeignKeys);
	}

	[Theory]
	[InlineData("MySql")]
	[InlineData("PostgreSql")]
	public void ServerStorageRequiresAnExplicitConnection(string driver)
	{
		Assert.Throws<InvalidOperationException>(() => StorageRegistration.GetConnection(driver, " "));
		const string CONNECTION = "Server=localhost;Database=reporting";
		Assert.Equal(CONNECTION, StorageRegistration.GetConnection(driver, CONNECTION));
	}

	[Fact]
	public async Task MemoryIsSharedAcrossScopesButNeverAcrossHosts()
	{
		var workspace = Guid.NewGuid();
		using var first = CreateHost();
		using var other = CreateHost();
		var entry = new DataSourceEntry { SourceId = "orders", Driver = "MySql" };

		using(var scope = first.CreateScope())
		{
			var repository = scope.ServiceProvider.GetRequiredService<IDataSourceRepository>();
			await repository.AddAsync(workspace, entry, TestContext.Current.CancellationToken);
			await repository.AddAsync(Guid.NewGuid(), entry, TestContext.Current.CancellationToken);
			await Assert.ThrowsAsync<InvalidOperationException>(() => repository.AddAsync(workspace, entry, TestContext.Current.CancellationToken).AsTask());
		}

		using var reader = first.CreateScope();
		Assert.Same(entry, Assert.Single(await reader.ServiceProvider.GetRequiredService<IDataSourceRepository>()
			.ListAsync(workspace, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken)));
		Assert.Empty(await other.GetRequiredService<IDataSourceRepository>().ListAsync(workspace, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task CatalogSharesDraftsWithinOneHostAndBindsReceiptsToTheScopedActor()
	{
		var token = TestContext.Current.CancellationToken;
		var workspace = Guid.NewGuid();
		var actor = "Alice";
		using var host = CreateHost(() => Principal(actor));
		using var other = CreateHost(() => Principal(actor));
		Assert.Throws<InvalidOperationException>(() => host.GetRequiredService<IReportRepository>());
		Assert.Null(host.GetService<MemoryReportRepository>());

		using var writer = host.CreateScope();
		var catalog = writer.ServiceProvider.GetRequiredService<IReportRepository>();
		Assert.Same(catalog, writer.ServiceProvider.GetRequiredService<IReportRepository>());
		Assert.Equal(IReportRepository.Capabilities.None, catalog.Features);
		Assert.Null(writer.ServiceProvider.GetService<IReportAuditRepository>());
		Assert.Empty(writer.ServiceProvider.GetServices<IReportAuditRepository>());
		var state = await catalog.SaveAsync(workspace, "daily", 0, new Source(), token);
		var result = await new ReportPublisher(catalog).PublishAsync(state, Guid.NewGuid(), cancellation: token);
		Assert.True(result.Succeeded, result.Code);

		actor = "alice";
		using var reader = host.CreateScope();
		var current = reader.ServiceProvider.GetRequiredService<IReportRepository>();
		Assert.NotSame(catalog, current);
		Assert.NotNull(await current.GetDraftAsync(workspace, "daily", token));
		Assert.Null(await current.FindAsync(result.Request, token));

		actor = "Alice";
		using var retry = host.CreateScope();
		Assert.Same(result.Receipt, await retry.ServiceProvider.GetRequiredService<IReportRepository>().FindAsync(result.Request, token));
		using var isolated = other.CreateScope();
		Assert.Null(await isolated.ServiceProvider.GetRequiredService<IReportRepository>().GetDraftAsync(workspace, "daily", token));
	}

	[Fact]
	public void CatalogRequiresOneIdentifierFromTheAuthenticatedIdentity()
	{
		Reject(null);
		Reject(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "Alice")])));
		Reject(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "Alice")], "host")));
		Reject(Principal(" "));
		Reject(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "Alice"), new Claim(ClaimTypes.NameIdentifier, "Bob")], "host")));
		Reject(new ClaimsPrincipal([new ClaimsIdentity("host"), new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "Alice")])]));

		static void Reject(ClaimsPrincipal? principal)
		{
			using var host = principal == null ? CreateHost() : CreateHost(() => principal);
			using var scope = host.CreateScope();
			Assert.Throws<UnauthorizedAccessException>(() => scope.ServiceProvider.GetRequiredService<IReportRepository>());
		}
	}

	[Theory]
	[InlineData("mysql")]
	[InlineData("postgres")]
	public void UnsupportedCatalogNeverFallsBackToOtherStorage(string driver)
	{
		using var host = CreateHost(() => Principal("Alice"), driver);
		using var scope = host.CreateScope();
		Assert.Throws<NotSupportedException>(() => scope.ServiceProvider.GetRequiredService<IReportRepository>());
	}

	[Fact]
	public void UnsupportedDriverNeverFallsBackToMemory()
	{
		Assert.Throws<InvalidOperationException>(() => StorageRegistration.GetDriver("unknown"));
		Assert.False(typeof(StorageRegistration).IsVisible);
		Assert.Equal("SQLite", StorageRegistration.GetDriver(null));
	}

	[Fact]
	public void MissingWorkspaceIsRejectedBeforeQueryingStorage()
	{
		var repository = new MemoryDataSourceRepository();
		Assert.Throws<ArgumentException>(() => repository.ListAsync(Guid.Empty, TestContext.Current.CancellationToken));
	}

	private static ClaimsPrincipal Principal(string actor) => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor)], "host"));

	private static Microsoft.Extensions.DependencyInjection.ServiceProvider CreateHost(Func<ClaimsPrincipal>? principal = null, string driver = "memory")
	{
		var services = new ServiceCollection();
		if(principal != null)
			services.AddScoped(_ => principal());

		var options = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["Reporting:Storage:Driver"] = driver,
		}).Build();
		new StorageRegistration().Register(services, options);
		return services.BuildServiceProvider(validateScopes: true);
	}

	private sealed class Source() : ReportDescriptorBase("daily", "daily", "rptj")
	{
		public override ValueTask<Stream> OpenAsync(CancellationToken cancellation = default)
		{
			cancellation.ThrowIfCancellationRequested();
			return ValueTask.FromResult(typeof(StorageRegistrationTests).Assembly.GetManifestResourceStream("snapshotView.rptj")!);
		}
	}
}
