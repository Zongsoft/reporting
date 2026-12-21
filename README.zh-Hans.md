# Zongsoft.Reporting

[English](README.md) · [简体中文](README.zh-Hans.md)

## 构建与测试

使用 .NET 11 SDK。目录存储依赖 Core 8.8.0、Data 8.3.0 和 SQLite 4.2.0 的精确版本。配置的 NuGet 源包含这三个包时，直接运行 `dotnet test Zongsoft.Reporting.slnx -c Release`。

发布前使用 PowerShell 7 从本地候选包还原。默认目录为相邻 [framework](https://github.com/Zongsoft/framework) 仓库的 `artifacts/nuget/transactions-8.8.0`。可用 `-Framework` 指定仓库或用 `-PackageDirectory` 直接指定包目录。其他依赖默认取自本机 NuGet 包目录，也可用 `-PackageSource` 指定源。

```powershell
./build/pack-framework.ps1
dotnet test Zongsoft.Reporting.slnx -c Release --no-restore
```

脚本将包还原到 `obj/framework-packages`，逐个核对三个候选包的 SHA-256。该目录存在时，后续还原也会使用它。切换包源或校验失败时，在干净的工作区重新还原。

目录写入需要独立的根事务，不能加入调用方的环境事务。只有根事务和唯一参与者都确认提交，写入才成功。`ReportCommitAborted` 表示已确认回滚。遇到 `ReportCommitUndetermined` 时，先核实目录中的实际版本和发布记录，再决定是否重试。
