# MaiPlay 文档

[项目首页](../README.md) · [使用指南](guide/player.md) · [白系理论值手元（B 站）](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

## 播放与练习

| 主题 | 使用指南 |
| --- | --- |
| 入门 | [安装与启动](guide/player.md#安装与启动) · [慢星预处理与换手](guide/player.md#慢星预处理与换手) |
| 选曲 | [谱面导入](guide/player.md#谱面导入) · [难度与镜像](guide/player.md#难度与镜像) |
| 回放 | [播放方式](guide/player.md#播放方式) · [播放控制](guide/player.md#播放控制) · [回放视角](guide/player.md#回放视角) · [输入日志](INPUT-REPLAY.md) |
| 复盘 | [判定与失误](guide/player.md#判定与失误) · [常见问题](guide/player.md#常见问题) |

## 手顺与算法

- [双星预处理](../README.md#双星预处理) · [白系 17 纵](../README.md#白系-17-纵) · [真人手元对照](../reports/technique-study/alternation.md#持续交叉的手元复核)
- [常见打法](TECHNIQUES.md) · [掐键、对拍与籼米](TECHNIQUES.md#连打掐键和交互) · [扫键与转圈](TECHNIQUES.md#扫键转圈和接力) · [一笔画与换手](TECHNIQUES.md#星星复打和换手)
- [手顺求解原理](HUMAN-PLANNER.md) · [求解报告](HUMAN-PLANNER.md#求解报告) · [运动模型](HUMAN-PLANNER.md#运动模型的范围)

## 开发与验证

- [开发指南](guide/development.md) · [构建与测试](guide/development.md#构建与测试) · [Windows 便携包](guide/development.md#windows-便携包)
- [手顺导出与复查](guide/development.md#手顺导出与复查) · [手顺回归](guide/development.md#手顺回归) · [输入格式与采样](INPUT-REPLAY.md#区域日志) · [批量评估](guide/development.md#批量评估)
- [Simai 谱面兼容性](CHART-COMPATIBILITY.md) · [皮肤与素材](SKIN-COMPATIBILITY.md) · [音频与音效](AUDIO.md)
- [MA2 转换与整库验收](OFFICIAL-CHARTS.md) · [水鱼查分器成绩上传](DIVING-FISH.md)

## 行为契约与架构决策

| 行为契约 | 架构决策 |
| --- | --- |
| [输入、判定与游玩模式](specs/gameplay.md) · [达成率、DX 分数与 Rating](specs/achievement.md) | [判定规则与上游版本](adr/0001-upstream-gameplay.md) |
| [手顺生成与核验](specs/gameplay.md#算法游玩) | [打法候选与动作搜索](adr/0002-pattern-human-planner.md) |
| [播放、镜头与设置](specs/player-settings.md) | [音乐与判定音效同步](adr/0003-replay-audio.md) · [多视角共享回放](adr/0004-replay-cameras.md) |

## 研究与验收记录

- [上游机制溯源](../research/upstream-gameplay.md) · [手顺对照](../reports/human-planner/README.md) · [打法研究](../reports/technique-study/README.md) · [性能测量](../research/planner-performance/README.md)
- [0.1.x 验收](VALIDATION.md) · [0.2.0 验收](GAMEPLAY-VALIDATION.md) · [早期求解器扫描](../research/human-planner/2026-10-08.md)

历史结果仅适用于记录中的版本、谱面和测试条件。当前版本的验证步骤见[手顺导出与复查](guide/development.md#手顺导出与复查)。
