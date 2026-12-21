# Zongsoft.Reporting

## 目录事务与候选包

- 维护目录写入前阅读 [Reporting 维护技能](SKILL.md)。写入入口拒绝环境事务，只在根和唯一参与者均确认提交后交付结果。取消、业务异常与回滚故障要分别验证，避免重复包装同一异常。
- `Directory.Packages.props` 精确约束 Core、Data 和 SQLite。验证候选包时用 `build/pack-framework.ps1` 还原并核对哈希，随后使用 `--no-restore`。不要用本地程序集、改写版本或全局缓存覆盖来绕过不匹配。
