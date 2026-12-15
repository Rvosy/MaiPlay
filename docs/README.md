# MaiPlay 文档

[返回首页](../README.md) · [在 B 站看《系ぎて》白谱演示](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

## 看谱和练手顺

| 想做什么 | 从这里开始 |
| --- | --- |
| 第一次用，想跟着奶娃打一段 | [用自带示例学换手](guide/player.md#跟着示例看一次换手) |
| 换自己的歌，试试镜像 | [打开谱面、选择难度和镜像](guide/player.md#打开自己的谱面) |
| 看清一串连打是谁接的 | [定位和慢放](guide/player.md#定位和慢放) · [切换视角](guide/player.md#选择视角) |
| 查时间轴上的红线 | [找到失误的原因](guide/player.md#找到失误的原因) |
| 播放不了、缺音乐或音画不同步 | [常见问题](guide/player.md#常见问题) |
| 回放别人给的手顺文件 | [加载输入日志](INPUT-REPLAY.md) |

## 开发与验证

- [运行源码、打包与测试](guide/development.md) · [导出手顺和判定报告](guide/development.md#生成并复查一份手顺) · [批量评估](guide/development.md#批量评估)
- [手顺求解原理](HUMAN-PLANNER.md) · [分手与打法细节](TECHNIQUES.md) · [输入格式与采样](INPUT-REPLAY.md#区域日志)
- [Simai 语法和时序](CHART-COMPATIBILITY.md) · [皮肤与素材](SKIN-COMPATIBILITY.md) · [音频和判定音效](AUDIO.md)
- [MA2 转换与整库检查](OFFICIAL-CHARTS.md) · [水鱼评估账号上传](DIVING-FISH.md)

### 行为契约与设计依据

| 行为契约 | 架构决策 |
| --- | --- |
| [输入、判定与游玩模式](specs/gameplay.md) · [达成率、DX 分数和 Rating](specs/achievement.md) | [固定上游判定基准](adr/0001-upstream-gameplay.md) |
| [手顺生成与核验](specs/gameplay.md#算法游玩) | [分离打法候选与动作搜索](adr/0002-pattern-human-planner.md) |
| [播放、镜头与设置](specs/player-settings.md) | [音频同步](adr/0003-replay-audio.md) · [多视角共享回放](adr/0004-replay-cameras.md) |

### 研究与历史结果

[上游机制溯源](../research/upstream-gameplay.md)记录参考版本及差异。[手顺对照](../reports/human-planner/README.md)、[打法研究](../reports/technique-study/README.md)和[性能测量](../research/planner-performance/README.md)保留各自的谱面范围与测量条件。

[0.1.x 验收](VALIDATION.md) · [0.2.0 验收](GAMEPLAY-VALIDATION.md) · [早期求解器扫描](../research/human-planner/2026-10-08.md)

历史结果仅对应当次版本和样本。复查当前代码请从[内置示例](guide/development.md#生成并复查一份手顺)开始。
