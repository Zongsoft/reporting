# 内部验证材料

以下资源用于确认设计假设和构造失败样本。验证结果只覆盖对应试验，项目实际进度见[HTML](../报表服务器-开发计划.html)。从仓库根目录运行，开发包准备见[构建说明](../../README.zh-Hans.md)。

| 主题 | 入口与应用范围 |
|---|---|
| 业务边界 | [区域日报](report-studio/calculation.md)、[交互示例](report-boundaries.html)、[权限与指标用例](report-contract.test.mjs) |
| 定义与供数 | DefinitionFileMeasurements、DefinitionHostMeasurements、RowProjectionMeasurements、RowReaderMeasurements 记录测量条件，不设跨机器性能承诺 |
| 数据访问 | database 中的消息命令、services 中的论坛样例、http 中的 .httpx、映射检查和输入，以及 HttpQueryChecks |
| 共享查询 | SharedDatasetApiChecks、SharedDatasetBinderChecks、HostRuleChecks 与 QueryCatalogChecks 验证固定描述和本次准备。SharedDatasetChecks 仅用于边界比较 |
| 单稿发布 | [发布实验](ReportPublicationChecks.cs)、[仓储与计划提供程序](publication/PublicationChecks.csproj)、[验证脚本](repository/verify.ps1) |
| 运行 | [运行契约](ReportRunnerChecks.cs)与[运行表实验](runs/RunChecks.cs)，业务提交仍须通过 S04 和 S05 |
| 脚本 | [脚本隔离与选型](script-engine/README.md) |

```powershell
node --test docs/evaluation/report-contract.test.mjs
$data = '../framework/Zongsoft.Data/src/bin/Debug/net11.0/Zongsoft.Data.dll'
./docs/evaluation/repository/verify.ps1 -DataAssembly $data
./docs/evaluation/repository/verify.ps1 -Reading -DataAssembly $data
./docs/evaluation/repository/verify.ps1 -Provider -DataAssembly $data
./docs/evaluation/repository/verify.ps1 -Runs -RunFramework ../framework
```

验证使用隔离的 SQLite。当前 Core 开发包与公开的 Data 8.2.0 在事务接口上不匹配。上述命令需要同级 framework 工作区内已构建的 Debug 程序集。运行表试验须使用 -RunFramework 同步编译引用与运行时程序集。单稿实验只替换隔离目录中的 Data，保留与报表一致的 Core 开发包。需要临时的 MySQL 和 PostgreSQL 时，另按设计稿的服务器验证环境运行。旧的多修订表、版本控制器、独立缓存分派、压缩器复制品和分片原型已经退出。快照测试直接使用 [核心库](../../core/test/Runtime/Snapshots)和[文件存储](../../storages/test/Snapshots)。
