# Zongsoft.Reporting

[English](README.md) · [简体中文](README.zh-Hans.md)

Zongsoft.Reporting 是面向 Zongsoft 框架的报表引擎，目标是用自研设计器、查看器、数据执行、渲染和报表服务器替换 GrapeCity ActiveReports。

应用可以直接提供已授权的数据生成报表，也可以独立部署报表服务器，管理共享数据集、报表发布和定时订阅。每张报表只保留一份草稿和至多一份当前发布稿。两种方式使用同一份报表定义，浏览、打印和导出共享固定的运行结果。

公共库支持[构造和编辑报表定义](docs/design/22-报表定义编程指南.md)、校验引用、绑定查询参数、读写报表定义文件、检查类型化数据批次和分派输出。应用可以将定义编译为可复用的只读计划，按槽供数或经宿主授权执行命名查询、共享数据集与内置区域比较，然后[在内存中执行报表或写入文件快照](docs/design/91-报表执行与文件快照使用指南.md)，按结果名重复读取。嵌入应用可用内存仓储覆盖草稿、发布当前单稿并核实原始操作回执。存储模块提供数据源目录、单机 SQLite 报表目录和本地快照存储。发布正文、依赖、回执和审计在同一事务中写入。排版模块按固定字格度量文本和表格，支持公式、五个版面区域、整行换页和续页表头。HTML 与 CSV 扩展能从同一快照输出物理页面和命名记录。Web 插件目前提供带认证约束的控制器基类。完整报表服务器、设计器、查看器和其他输出格式仍待实现。当前定义版本为 0.2，支持 JSON（`.rptj`）和 XML（`.rptx`）。

## 构建与测试

使用 .NET 11 SDK。目录存储依赖 Core 8.8.0、Data 8.3.0 和 SQLite 4.2.0 的精确版本。配置的 NuGet 源包含这三个包时，直接运行 `dotnet test Zongsoft.Reporting.slnx -c Release`。

发布前使用 PowerShell 7 从本地候选包还原。默认目录为相邻 [framework](https://github.com/Zongsoft/framework) 仓库的 `artifacts/nuget/transactions-8.8.0`。可用 `-Framework` 指定仓库或用 `-PackageDirectory` 直接指定包目录。其他依赖默认取自本机 NuGet 包目录，也可用 `-PackageSource` 指定源。

```powershell
./build/pack-framework.ps1
dotnet test Zongsoft.Reporting.slnx -c Release --no-restore
```

脚本将包还原到 `obj/framework-packages`，逐个核对三个候选包的 SHA-256。该目录存在时，后续还原也会使用它。切换包源或校验失败时，在干净的工作区重新还原。

目录写入需要独立的根事务，不能加入调用方的环境事务。只有根事务和唯一参与者都确认提交，写入才成功。`ReportCommitAborted` 表示已确认回滚。遇到 `ReportCommitUndetermined` 时，先核实目录中的实际版本和发布记录，再决定是否重试。

| 模块 | 解决方案 | 模块接口 |
|---|---|---|
| 公共库 | [Zongsoft.Reporting](core/Zongsoft.Reporting.slnx) | 定义、数据、运行、订阅和输出契约 |
| 系统存储 | [Zongsoft.Reporting.Storages](storages/Zongsoft.Reporting.Storages.slnx) | [Zongsoft.Reporting.Storages.Web](storages/api/src/Zongsoft.Reporting.Storages.Web.csproj) |
| 分页排版 | [Zongsoft.Reporting.Rendering](rendering/Zongsoft.Reporting.Rendering.slnx) | [Zongsoft.Reporting.Rendering.Web](rendering/api/src/Zongsoft.Reporting.Rendering.Web.csproj) |

## 设计资料

- [开发进度与验收（离线 HTML）](docs/报表服务器-开发计划.html)
- [维护与设计索引](docs/README.md)
- [0.2 双格式样例](core/test/Definitions/Examples)
- [ActiveReports 替换与业务适配](docs/design/16-ActiveReports替换与业务适配.md)
