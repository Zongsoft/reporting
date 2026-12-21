# Zongsoft.Reporting

[English](README.md) · [简体中文](README.zh-Hans.md)

Zongsoft.Reporting is a reporting engine in development for the Zongsoft framework. It aims to replace GrapeCity ActiveReports with an independent designer, viewer, execution and rendering services, and a report server.

The design supports two use cases. An application can supply authorized data to generate a report locally. A server can manage shared data sets, keep one draft and one current publication per report, and deliver scheduled reports. Both use the same definition model and render from fixed results.

The shared library supports [building and editing report definitions](docs/design/22-报表定义编程指南.md), validating references and binding query parameters. It also opens report streams, validates typed batches and dispatches output. Applications can [execute reports in memory or save a file snapshot](docs/design/91-报表执行与文件快照使用指南.md) and read the results repeatedly. An in-memory repository supports conditional draft saves, publication replacement and receipt verification. The storage module provides a data source catalog, a single-host SQLite report catalog and a local snapshot store. A publication commits the report, dependencies, receipt and audit entry in one transaction. The layout module measures text and tables, paginates details and repeats column headings. HTML and CSV plugins render pages and export named records from the same snapshot. The Web plugins provide authenticated controller base classes. The full server, designer, viewer and additional export formats are still planned. The library reads and writes version 0.2 definitions as JSON (`.rptj`) and XML (`.rptx`).

## Build and test

Use the .NET 11 SDK. Catalog storage requires the exact versions of Core 8.8.0, Data 8.3.0, and SQLite 4.2.0. Once your configured NuGet sources contain all three packages, run `dotnet test Zongsoft.Reporting.slnx -c Release`.

To test local candidates before release, use PowerShell 7. The default package directory is `artifacts/nuget/transactions-8.8.0` in the adjacent [framework](https://github.com/Zongsoft/framework) checkout. Use `-Framework` to select a checkout or `-PackageDirectory` to specify the package directory directly. Other dependencies come from the local NuGet package directory unless you set `-PackageSource`.

```powershell
./build/pack-framework.ps1
dotnet test Zongsoft.Reporting.slnx -c Release --no-restore
```

The script restores into `obj/framework-packages` and checks the SHA-256 hash of each of the three candidates. Subsequent restores use this directory while it exists. Restore in a clean workspace after switching sources or if a hash check fails.

Catalog writes require an independent root transaction and reject an ambient transaction. A write succeeds only when the root and its sole participant both confirm the commit. `ReportCommitAborted` means rollback was confirmed. For `ReportCommitUndetermined`, check the stored version and publication record before deciding whether to retry.

| Module | Solution | Module API |
|---|---|---|
| Shared library | [Zongsoft.Reporting](core/Zongsoft.Reporting.slnx) | Definitions, data, runtime, subscriptions and output contracts |
| Storage | [Zongsoft.Reporting.Storages](storages/Zongsoft.Reporting.Storages.slnx) | [Zongsoft.Reporting.Storages.Web](storages/api/src/Zongsoft.Reporting.Storages.Web.csproj) |
| Layout | [Zongsoft.Reporting.Rendering](rendering/Zongsoft.Reporting.Rendering.slnx) | [Zongsoft.Reporting.Rendering.Web](rendering/api/src/Zongsoft.Reporting.Rendering.Web.csproj) |

## Design resources

- [Progress and acceptance dashboard (offline, Chinese)](docs/报表服务器-开发计划.html)
- [Design guide and implementation sequence (Chinese)](docs/README.md)
- [Version 0.2 examples](core/test/Definitions/Examples)
- [ActiveReports replacement and application integration (Chinese)](docs/design/16-ActiveReports替换与业务适配.md)
