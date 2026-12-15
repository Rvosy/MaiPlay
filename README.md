<div align="center">

# MaiPlay

舞萌 DX 手顺模拟器

[下载 Windows 版](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip) · [白系理论值手元（B 站）](https://www.bilibili.com/video/BV1t8UAzFEmJ/) · [使用指南](docs/guide/player.md) · [手顺算法](#手顺算法) · [项目文档](docs/README.md)

</div>

MaiPlay 读取 Simai 谱面，算出双手的分工和走位，再用 3D 手元演示。为了尽量还原上机手顺，求解器会估算双手的移速和转向时的惯性，也会检查交叉时会不会卡手。

打高速纵连和交互时，除了正攻，奶娃也会试掐键、狗刨、对拍和内外籼米等邪道。遇到连着的星星，可以一笔画，也可以中途换手。慢星里夹了键，还能先做预处理，腾出手来接键。

第一人称看落点，第三人称看交叉和回手。两个视角可以同屏慢放，切到 2D 还能逐帧检查蹭键和蹭星的位置。

[![《系ぎて》Re:MASTER 双视角回放，点击观看白系理论值手元](docs/assets/tsunagite-dual.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

## 打法演示

### 双星预处理

这组对向双星，右手一掌带过中段，两边各留一截。等拍子到了，左右手各补一边，刚好避开交叉。

![对向双星预处理，右手一掌带过中段，双手分侧补尾](docs/assets/double-slide.gif)

### 白系 17 纵

《系ぎて》Re:MASTER 2 分 04 秒，17 纵左起，双手交替掐八下。最后一颗左手单点，右手直接接内扫。

[![白系高速纵连掐键，点击观看完整手元](docs/assets/tsunagite-jack.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

[真人手元对照](reports/technique-study/preparation.md) · [常见打法](docs/TECHNIQUES.md)

## 快速上手

1. [下载 Windows x64 便携包](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip)，完整解压后双击 `MaiPlay.exe`。
2. 拖入歌曲文件夹、`maidata.txt` 或单曲 ZIP，选择难度。首次启动也可以直接用内置谱面。
3. 点「计算手顺」，完成后按空格播放。↑ / ↓ 调整倍速，← / → 逐帧回看。

[播放控制](docs/guide/player.md#播放控制) · [判定与失误](docs/guide/player.md#判定与失误) · [常见问题](docs/guide/player.md#常见问题)

## 手顺算法

[HumanPlanner](src/MaiPlay.Core/Planning/HumanPlanner.cs) 采用规则驱动的束搜索（Beam Search）。输入是一张指定难度的谱面，输出是双手轨迹、逐音符判定和运动诊断。每轮搜索先排出动作，再把双手轨迹转换成按键和触屏事件，交给播放器使用的同一套判定器。求解器根据实际失误调整动作，重新回放验证。

```mermaid
flowchart TD
    A["Simai 解析 · 难度与镜像"] --> B["输入需求与配置识别"]
    A --> C["接触轨迹与动作变体"]
    B --> D["束搜索 · 分手与时机"]
    C --> D
    D --> E["双手关键帧与输入事件"]
    E --> F["240 Hz 判定与运动检查"]
    F -->|误触或漏判| G["接触反馈与局部重排"]
    G --> D
    F --> H["打法优化与整谱复核"]
    H -->|HandPlan| I["播放器 · 三维手元"]
    H -->|HandPlan| J["轨迹与判定报告"]
```

### 谱面解析与动作编译

[SimaiParser](src/MaiPlay.Core/Charts/SimaiParser.cs) 将 BPM、分拍、偏移和时长换算成音乐时间，按难度生成 `Chart`。桌面端选定难度后，先对键位、触区和星星的路径应用[镜像变换](src/MaiPlay.Core/Charts/ChartMirror.cs)，再将谱面交给求解器。星头和星星分开编号，可以分给不同的手。

| 阶段 | 实现 |
| --- | --- |
| [输入需求](src/MaiPlay.Core/Planning/GameplayDemand.cs) | 每个音符编译为一条 `GameplayDemand`，记录通道、目标区域和起止时间。星头按打键的时间排，星星按起划的时间排。 |
| [接触轨迹](src/MaiPlay.Core/Planning/ContactTrajectoryCompiler.cs) | 将键位、触区和星星的路径转换成带时间的接触点。外键用指腹，触摸默认用掌面。普通星星单独回放，按判定结果校准收尾时间，Wi-Fi 生成两手同步的轨迹。 |
| [配置识别](src/MaiPlay.Core/Planning/PatternAnalyzer.cs) | 按动作的起始时间识别双押、纵连、交互、轴、扫键、星星等配置。每条需求只归入一段。分段不重置手位，长按和星星可以跨段占手。 |
| [打法候选](src/MaiPlay.Core/Planning/TechniqueCandidates.cs) | 为每段指定可选的左右手分配、处理顺序、扫动方向和偏好代价，同时保留自由分手。前一颗星星的星尾和下一颗的起点在键位、坐标、时间上都重合，且前后各只有一种[连接方式](src/MaiPlay.Core/Planning/SlideConnections.cs)时，求解器会比较一笔画和换手两种打法。 |

### 状态转移与运动约束

[`PlanPass`](src/MaiPlay.Core/Planning/Search/HumanPlanner.Beam.cs) 首轮从双手空闲的状态出发。每个状态保存左右手最近的动作、交叉状态、未分配的动作数、累计代价和父节点。处理下一条需求时，搜索按打法枚举可用的手、动作变体和时间偏移。每次成功分配都会生成一个子状态。无法分配时，搜索可以记录缺口继续计算，保留其余音符的手顺。

[`Assign`](src/MaiPlay.Core/Planning/Search/HumanPlanner.Assignment.cs) 检查动作能否衔接。普通移位的可用时间取决于上一动作的释放时刻，连扫沿键圈计算弧长，一笔画还要检查两颗星星交接的时间和位置。[运动模型](src/MaiPlay.Core/Motion/HumanMotionModel.cs)对不可行的动作直接剪枝，对可行的动作计算代价。

| 约束或偏好 | 对搜索的影响 |
| --- | --- |
| 移动速度 | 当 `路程 > 可用时间 × 速度上限` 时淘汰该动作。超过偏好速度但仍能赶到时，增加移动代价。 |
| 连打与转向 | 同手复击间隔低于偏好值（默认 125 ms）时增加代价。`ExitTurnCost` 用上一动作的末速度与下一次位移的夹角估算惯性影响。夹角超过 90° 后，折返越急、空档越短，代价越高。 |
| 交叉与避让 | 双手同时接触时，[碰撞检测](src/MaiPlay.Core/Motion/HandCollisionAnalyzer.cs)计算相邻关键帧之间两手的最近距离。手部圆重叠会阻止分配，左右手投影交叉只影响排序。 |
| 接触覆盖 | 已有动作可能顺带完成其他音符。[覆盖检查](src/MaiPlay.Core/Planning/Search/DemandCoverageProbe.cs)用已有输入单独回放目标音符，如果能打出 Critical Perfect，就不再为这个音符增加缺口代价，最终成绩仍由整谱判定。 |

### 束搜索与剪枝

每种打法在段内逐条扩展候选，整段结束后再合并不同打法的候选。两处都用同一套[剪枝规则](src/MaiPlay.Core/Planning/Search/HumanPlanner.Pruning.cs)。先比较未分配动作数，再比较累计代价与后续衔接的预估代价之和。一串星星快划完时，搜索还会看后面两组按键或触屏动作，这部分估值只用于剪枝，不计入最终动作代价。

为避免候选过于相似，算法先保留不同的左右手布局。还有名额时，再从每种布局中选出左手或右手最早空出的方案。

`Shifts` 给出相对动作模板的基础时间偏移。外键尝试原时刻和前后 12.5 ms，Touch 与 TouchHold 还会比较提前或延后 25、75、125 ms 的方案，星星则尝试原时刻和前后 60、120 ms。偏移只改变动作时间，音符的判定窗口保持不变。

### 轨迹还原与判定

`Verify` 沿父节点回溯，`BuildTracks` 将动作按左右手分别拼成 `HandTrack`。每个关键帧包含时间、手位和接触部位。连续扫键会替换前一键原定的抬手帧。从外键转到内屏或从内屏转回外键时，可以提前收手，为下一次落手留出时间。

[HandReplay](src/MaiPlay.Core/Input/HandReplay.cs) 在 240 Hz 时间网格和原始关键帧上采样，插值计算手位与触点，再由 [ContactMapper](src/MaiPlay.Core/Input/ContactMapper.cs) 求出每个接触圆覆盖的区域。覆盖范围变化时生成按下或释放事件，按触点应用输入延迟后排序。同一区域可以有多个输入源，最后一个来源离开后才算松开。

[PlaybackSession](src/MaiPlay.Core/Gameplay/PlaybackSession.cs) 以音乐零点为基准，每秒推进 240 次。每次采样按 Tap、Hold、Slide、Touch、TouchHold 的顺序判定。同一采样内，每个按键或触区的按下边沿最多供一次[头判](src/MaiPlay.Core/Gameplay/HeadJudgements.cs)使用。长按结合头判和持续按压比例结算，[星星](src/MaiPlay.Core/Gameplay/SlideJudgements.cs)按路径依次检查判定区，Wi-Fi 的三条分支都完成后才结算成功。求解器通过[回放核验](src/MaiPlay.Core/Planning/PlanVerification.cs)收集最终判定、达成率、DX 分和星星各分支的剩余判定区。

### 判定反馈与局部重排

候选完成回放后，`Better` 依次比较碰撞数、超速段数、没拿到 Critical Perfect 的音符数、达成率、缺口数和搜索代价。前一项相同才比较下一项，因此即使 DX 分达到理论值，动作超速或双手碰撞也会影响取舍。

[判定反馈](src/MaiPlay.Core/Planning/Search/PlannerTimingFeedback.cs)沿输入来源追溯误触或漏判。提前触发时可以缩小接触面、提前离区或推迟落手。持续占键挡住下一次头判时，可以将导致占键的连扫改为抬手点按。

`Recover` 在快速试算中只尝试一次缩小接触面。完整搜索中每条恢复路线最多进行两轮接触反馈，随后再检查干扰后续按键的扫键动作。只改动时机或禁扫条件时，求解器复用上轮保留的状态，从第一个受影响的配置重新展开。接触形状、动作集合或搜索模式改变时，从头搜索。

[自适应搜索](src/MaiPlay.Core/Planning/Search/HumanPlanner.Repair.cs)把计算量集中在失误附近。默认参数下，超过 64 个音符的谱面先快速试算，短谱直接使用完整搜索。

| 搜索范围 | 束宽上限 | 每轮回放候选上限 |
| --- | ---: | ---: |
| 整谱快速试算 | 12 | 1 |
| 局部重排或整谱完整搜索 | 64 | 4 |

快速试算通过时直接进入整谱动作优化。仍有失误时，局部重排会合并相邻失误，避开长按、连扫和共用接触，在双手有足够时间移动的空档切分。局部解通过后，程序恢复原音符编号，拼接两手轨迹，再核验整首谱。接不上时向两端扩大范围。累计重搜的音符数达到全谱规模时，改用完整搜索，并保留已有方案参与比较。

### 动作优化

`PlanRoute` 在每次搜索后检查星星能否换手、做[预处理](src/MaiPlay.Core/Planning/Slides/SlowSlide.cs)，或用[一只手同时划两颗星星](src/MaiPlay.Core/Planning/Slides/SharedSlides.cs)。`PlanAdaptive` 选定全曲手顺后，`Plan` 再根据键型和两手的回位时间尝试邪道。

- [对拍](src/MaiPlay.Core/Planning/Strikes/PalmAlternation.cs)适用于每两键相邻、前后两组方向相反的快串。逐颗交替打来不及回手时，求解器会尝试在内屏交替落掌，逐颗核对触区的触发时间。
- [掐键](src/MaiPlay.Core/Planning/Strikes/PinchStrike.cs)利用外键和内屏的响应时间差。默认按两帧（约 33 ms）估算，两次输入都要落在各自的 Critical Perfect 判定窗内。
- [内外籼米](src/MaiPlay.Core/Planning/Strikes/PalmTrill.cs)用于超高速相邻交互。每四颗一轮，外手扫两键，内手一掌接两颗，给外手留出回位时间。求解器会核对整段的拍距和回手时间，短交互仍按逐颗交替处理。

[动作替换](src/MaiPlay.Core/Planning/TechniqueVerification.cs)要求目标音符全部判为 Critical Perfect，其他音符保持原判或提升到 Critical Perfect，并通过速度与碰撞检查。最后，[离屏回手](src/MaiPlay.Core/Planning/HandPreparation.cs)根据前后动作安排加减速、绕行和预备手位。只有按键和触屏事件逐条一致，才能沿用已有判定。

### 回放与导出

[HandPlan](src/MaiPlay.Core/Planning/HandPlan.cs) 保存轨迹、动作分配、逐音符结果、缺口和运动诊断。同一份轨迹有三种用途。

- [播放器](src/MaiPlay/MainWindow.Playback.cs)用 `HandReplay.Events` 驱动判定和计分，按当前音乐时间显示手位、按键与触区状态。
- [PlayerMotion](src/MaiPlay.Core/Motion/PlayerMotion.cs) 将面板坐标转换到三维空间，根据手掌位置和朝向推算手腕，再通过两段式逆运动学求出肘部位置。部分动作会参考三维姿势检查双臂干涉，音符判定始终使用接触事件。
- [离线工具](tests/MaiPlay.GameplayHarness/Program.cs)将双手轨迹写入 `hands.json`，将逐音符判定、成绩和诊断写入 `results.json`。

全曲只有 Critical Perfect 和 Perfect 就是 **AP**。在 AP 的基础上，所有 Break 都拿到 Critical Perfect 才是 **AP+**。有 Break 的谱面此时达成率为 101.0000%，但普通音符每出一个 Perfect，DX 分仍会少 1 分。

求解器以 **DX 分理论值（MAX-0）** 为目标，每颗音符都要拿到 Critical Perfect。`isSolved` 还要求双手没有动作缺口，并且通过移速和碰撞检查。束搜索会舍弃部分候选，未解的谱面仍可能有可行手顺。速度上限和手掌尺寸均为估算值，运动模型没有覆盖全部关节活动范围和体力限制。

[算法细节与参数](docs/HUMAN-PLANNER.md) · [各类打法的适用条件](docs/TECHNIQUES.md) · [输入日志格式](docs/INPUT-REPLAY.md) · [手顺导出与复查](docs/guide/development.md#手顺导出与复查)

## 致谢与许可

感谢 [MajdataPlay](https://github.com/TeamMajdata/MajdataPlay) 及其贡献者。演示视频使用的 [Light DX 皮肤](https://www.bilibili.com/video/BV1sK4y1q78u/) 由成瀬鹿嶼narase_KASI 制作。

MaiPlay 源码采用 [GPL-3.0](LICENSE)。皮肤、音效等素材的权利归各自权利人所有，详见[第三方声明](THIRD-PARTY-NOTICES.md)。
