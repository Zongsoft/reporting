# Zongsoft.Reporting

## 开发任务与进度同步

按 docs/planning/milestones.psv 的阶段和 tasks.psv 的依赖顺序连续开发。阶段内自行评审、实现和验证，无需逐项等待用户确认。每项任务完成后同步文档，整阶段达到退出条件后再通知用户并继续推进。遇到必须由用户决定或授权的阻碍时，说明具体原因。

每次开发任务都同步维护 docs/planning/tasks.psv 和 docs/planning/checks.psv，并把进度更新与实现一同交付。新增任务先登记范围、前置、负责模块及验收条件。按实际证据区分已设计、部分完成与已完成。只有满足验收且有产品测试或正式验收记录时才能标为已完成。未完成或受阻时记录原因与剩余范围。

遵循 [维护说明](docs/planning/README.md)，从仓库根目录运行以下命令，确认生成结果一致。

```powershell
node docs/planning/build-plan.mjs
node docs/planning/build-plan.mjs --check
node --test docs/planning/plan.test.mjs
```

向用户报告进度时使用 [开发计划 HTML](docs/报表服务器-开发计划.html)。所有进度和验收依据都应能在 HTML 内直接核实。Markdown、PSV、CSV 及实验资料归内部维护，无需用户另行查看或手工修改。

## 目录事务与依赖

- 维护目录写入前阅读 [Reporting 维护技能](SKILL.md)。写入入口拒绝环境事务，只在根和唯一参与者均确认提交后交付结果。取消、业务异常与回滚故障要分别验证，避免重复包装同一异常。
- 在 `Directory.Packages.props` 维护 `Zongsoft.Core`、`Zongsoft.Data` 和 `Zongsoft.Data.SQLite` 的最低版本。升级时核对实际还原的版本，使用 .NET 11 在解决方案根目录运行 `dotnet test Zongsoft.Reporting.slnx -c Release`。

## 文档与协作

- 区分本仓库的报表引擎与 Framework 中的 `Zongsoft.Reporting` 公共抽象。按[维护指南](SKILL.md)核对受影响的契约、测试、示例和文档。对外同步限于已确认公开的契约，逐字摘录须能追溯到公开提交。
- 日常开发、验证和提交以本仓库为范围。仅在明确要求跨仓库同步时才检查或修改 `skills`、`documentation` 等仓库。分别报告无法同步的内容和原因，不因其他仓库缺失、工作树未清理或检查失败而阻塞本仓库提交。
- 示例使用虚构数据和配置，注明开源来源并遵守许可。检查正文、文件名、链接、元数据及生成物，确保不含凭据、个人路径或内部标识，且能脱离私有依赖运行。
- 只读任务仅报告差异。保留已有改动，未经明确授权不提交、推送或发布。
