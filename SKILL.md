---
name: zongsoft-reporting-maintenance
description: 维护 Reporting 的目录写入事务、SQLite 依赖与回归测试，排查提交结果不确定、取消或回滚异常。
---

# 目录事务

先读 [开发约定](AGENTS.md) 和 [构建与测试](README.zh-Hans.md#构建与测试)。从 [ReportRepository](storages/src/Catalogs/ReportRepository.cs) 追踪写入、审计和终结，按以下边界检查。

- 读写前拒绝环境事务。写入结果在根事务和唯一参与者均确认提交后才可返回。清理与通知故障单独记录。
- 在终结请求被接受前，失败可调用 `RollbackAsync(error)`。回滚失败已包含业务异常，避免再次聚合。终结开始后依据 `Context.Completion` 判断，不能根据取消令牌推断已回滚。
- 对照 [事务测试](storages/test/Catalogs/ReportRepositoryTests.Transactions.cs) 核实作用域、审计、预取消、提交后取消和双重异常。使用独立 SQLite 文件并从新连接检查实际数据。

## 验证依赖与目录事务

[中央版本文件](Directory.Packages.props) 声明包的最低版本。[公共库](core/src/Zongsoft.Reporting.csproj) 引用 Core，[存储模块](storages/src/Zongsoft.Reporting.Storages.csproj) 引用 Data，[存储测试](storages/test/Zongsoft.Reporting.Storages.Tests.csproj) 引用 SQLite 驱动。升级时检查存储测试项目实际解析的直接和传递依赖。

```powershell
dotnet package list --project storages/test/Zongsoft.Reporting.Storages.Tests.csproj --include-transitive
dotnet test storages/test -c Release --filter FullyQualifiedName~ReportRepositoryTests
dotnet test Zongsoft.Reporting.slnx -c Release
```

按 [计划维护说明](docs/planning/README.md) 更新验收依据。目录测试与正式目录的备份还原、锁竞争和单机部署限制分别验收。
