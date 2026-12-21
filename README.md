# Zongsoft.Reporting

[English](README.md) · [简体中文](README.zh-Hans.md)

## Build and test

Use the .NET 11 SDK. Catalog storage requires the exact versions of Core 8.8.0, Data 8.3.0, and SQLite 4.2.0. Once your configured NuGet sources contain all three packages, run `dotnet test Zongsoft.Reporting.slnx -c Release`.

To test local candidates before release, use PowerShell 7. The default package directory is `artifacts/nuget/transactions-8.8.0` in the adjacent [framework](https://github.com/Zongsoft/framework) checkout. Use `-Framework` to select a checkout or `-PackageDirectory` to specify the package directory directly. Other dependencies come from the local NuGet package directory unless you set `-PackageSource`.

```powershell
./build/pack-framework.ps1
dotnet test Zongsoft.Reporting.slnx -c Release --no-restore
```

The script restores into `obj/framework-packages` and checks the SHA-256 hash of each of the three candidates. Subsequent restores use this directory while it exists. Restore in a clean workspace after switching sources or if a hash check fails.

Catalog writes require an independent root transaction and reject an ambient transaction. A write succeeds only when the root and its sole participant both confirm the commit. `ReportCommitAborted` means rollback was confirmed. For `ReportCommitUndetermined`, check the stored version and publication record before deciding whether to retry.
