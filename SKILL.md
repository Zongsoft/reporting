---
name: zongsoft-reporting-maintenance
description: 维护 Reporting 的目录写入事务、SQLite 依赖与候选包验证，排查提交结果不确定、取消或回滚异常。
---

# 目录事务

先读 [开发约定](AGENTS.md) 和 [构建与测试](README.zh-Hans.md#构建与测试)。从 [ReportRepository](storages/src/Catalogs/ReportRepository.cs) 追踪写入、审计和终结，按以下边界检查。

- 读写前拒绝环境事务。写入结果在根事务和唯一参与者均确认提交后才可返回。清理与通知故障单独记录。
- 在终结请求被接受前，失败可调用 `RollbackAsync(error)`。回滚失败已包含业务异常，避免再次聚合。终结开始后依据 `Context.Completion` 判断，不能根据取消令牌推断已回滚。
- 对照 [事务测试](storages/test/Catalogs/ReportRepositoryTests.Transactions.cs) 核实作用域、审计、预取消、提交后取消和双重异常。使用独立 SQLite 文件并从新连接检查实际数据。

## 验证候选包

从 [中央版本文件](Directory.Packages.props) 核对三个精确版本。在干净工作区按 [还原脚本](build/pack-framework.ps1) 的参数指定候选包目录。脚本只还原和校验哈希。复用同版本包前须确认其内容一致。不要改写版本或覆盖用户缓存。

```powershell
./build/pack-framework.ps1
dotnet test storages/test -c Release --no-restore --filter FullyQualifiedName~ReportRepositoryTests
dotnet test Zongsoft.Reporting.slnx -c Release --no-restore
```

按 [计划维护说明](docs/planning/README.md) 更新验收依据。目录测试与正式目录的备份还原、锁竞争和单机部署限制分别验收。
