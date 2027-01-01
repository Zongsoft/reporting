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
using Microsoft.Extensions.DependencyInjection.Extensions;

using Zongsoft.Data;
using Zongsoft.Services;
using Zongsoft.Configuration;

using Zongsoft.Reporting.Data;
using Zongsoft.Reporting.Catalogs;
using Zongsoft.Reporting.Runtime.Snapshots;
using Zongsoft.Reporting.Storages.Snapshots;

namespace Zongsoft.Reporting.Storages;

/// <summary>Internal registration discovered by the management plugin.</summary>
internal sealed class StorageRegistration : IServiceRegistration
{
	#region 服务注册
	public void Register(IServiceCollection services, IConfiguration configuration)
	{
		// 根目录只在本宿主内共享。对外仅提供已绑定操作者的作用域仓储。
		services.TryAddSingleton<MemoryCatalog>();
		services.TryAddScoped<IReportRepository>(provider =>
		{
			var actorId = GetActor(provider.GetService<ClaimsPrincipal>());
			var options = configuration ?? provider.GetRequiredService<IConfiguration>();
			var driver = GetDriver(options["Reporting:Storage:Driver"]);

			if(driver == "memory")
				return provider.GetRequiredService<MemoryCatalog>().Reports.ForActor(actorId);
			if(driver != "SQLite")
				throw new NotSupportedException(Properties.Resources.Catalog_Unsupported_Message);

			var accessor = GetAccessor(provider.GetRequiredService<IDataAccessorProvider>(), driver, options["Reporting:Storage:Connection"]);
			return new Catalogs.ReportRepository(accessor, actorId);
		});

		// 审计范围由宿主另行授权。已知不支持审计的驱动不登记该服务。
		if(configuration == null || GetDriver(configuration["Reporting:Storage:Driver"]) == "SQLite")
		{
			services.TryAddScoped<IReportAuditRepository>(static provider =>
				(provider.GetRequiredService<IReportRepository>() as IReportAuditRepository)!);
		}

		services.TryAddSingleton<ISnapshotStore>(provider =>
		{
			var options = configuration ?? provider.GetRequiredService<IConfiguration>();
			var root = options["Reporting:Storage:Snapshots"];

			if(string.IsNullOrWhiteSpace(root))
				throw new InvalidOperationException(Properties.Resources.Snapshot_Root_Message);

			return new FileSnapshotStore(root);
		});

		// Each host owns its own catalog. Resolve after the framework has loaded the driver plugins.
		services.AddSingleton<IDataSourceRepository>(provider =>
		{
			var options = configuration ?? provider.GetRequiredService<IConfiguration>();
			var driver = GetDriver(options["Reporting:Storage:Driver"]);
			if(driver == "memory")
				return new MemoryDataSourceRepository();

			var accessor = GetAccessor(provider.GetRequiredService<IDataAccessorProvider>(), driver, options["Reporting:Storage:Connection"]);
			return new DataSourceRepository(accessor);
		});
	}
	#endregion

	#region 身份绑定
	private static string GetActor(ClaimsPrincipal? principal)
	{
		if(principal?.Identity is not ClaimsIdentity { IsAuthenticated: true } identity ||
			identity.FindFirst(ClaimTypes.NameIdentifier)?.Value is not string actorId ||
			string.IsNullOrWhiteSpace(actorId) || principal.FindAll(ClaimTypes.NameIdentifier).Skip(1).Any())
			throw new UnauthorizedAccessException(Properties.Resources.Catalog_Actor_Message);

		return actorId;
	}
	#endregion

	#region 数据访问
	internal static string GetDriver(string? value) => value?.Trim().ToLowerInvariant() switch
	{
		null or "sqlite" => "SQLite",
		"mysql" => "MySql",
		"postgres" => "PostgreSql",
		"memory" => "memory",
		_ => throw new InvalidOperationException(Properties.Resources.Storage_InvalidDriver_Message),
	};

	private static IDataAccessor GetAccessor(IDataAccessorProvider provider, string driverName, string? connection)
	{
		if(!ConnectionSettings.Drivers.TryGetValue(driverName, out var driver))
			throw new InvalidOperationException(Properties.Resources.Storage_DriverUnavailable_Message);

		var name = Module.Current.Name;
		var settings = driver.GetSettings(name, GetConnection(driver.Name, connection));
		// Never fall back to an unrelated default database.
		return provider.GetAccessor(name, new DataAccessOptions([settings]));
	}

	internal static string GetConnection(string driver, string? connection)
	{
		if(!string.IsNullOrWhiteSpace(connection))
			return connection;

		if(!string.Equals(driver, "SQLite", StringComparison.OrdinalIgnoreCase))
			throw new InvalidOperationException(Properties.Resources.Storage_ConnectionRequired_Message);

		var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		if(string.IsNullOrWhiteSpace(root))
			throw new InvalidOperationException(Properties.Resources.Storage_PathRequired_Message);

		var file = Path.Combine(root, "Zongsoft", "Reporting", "reporting.db");
		// Installation owns schema creation. Do not silently create a second catalog.
		return $"Database={file};Mode=ReadWrite;ForeignKeys=true";
	}
	#endregion

	#region 嵌套类型
	private sealed class MemoryCatalog
	{
		public MemoryReportRepository Reports { get; } = new();
	}
	#endregion
}
