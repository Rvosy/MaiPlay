# MaiPlay 开发约定

通用协作规则沿用全局 `AGENTS.md`。本项目统一使用 `main`，除非用户明确要求，不新建分支。

## 游戏术语

- 界面、判定明细和报告沿用舞萌 DX 的名称，如 Critical Perfect、Perfect、Break 和 Slide。代码字段写全称，避免自造缩写。
- 玩家说的「大P」「小P」分别指 Critical Perfect 和 Perfect。口头叫法只作理解参考，不用来改名，也不把 Critical Perfect 缩写成 CP。
- README 和使用指南面向熟悉游戏的玩家。讲打法时用星星、一笔画、预处理、对拍、籼米等社区常用词。引用界面时按控件原文写。
- AP+ 和 DX 分理论值分开判断。判定枚举、计分规则和两者的区别见[达成率与 DX 分数](docs/specs/achievement.md)。

## 开发与验证

- 从[文档总览](docs/README.md)查找行为契约和架构决策。修改判定或手顺前核对 `docs/specs/` 和 `docs/adr/`。长期契约变化更新对应 Spec，重要架构取舍变化更新 ADR。
- [开发指南](docs/guide/development.md)列出构建、回放和批量评估命令。改手顺时用 GameplayHarness 回放，分别核对逐音判定、运动约束和已解状态。
- `research/` 和 `reports/` 保留原始实验条件与结果。区分已实现、已验证和已发布的行为。

```sh
dotnet test tests/MaiPlay.Tests -c Release
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --plan samples/HandReplay artifacts/hand-demo 4
```
