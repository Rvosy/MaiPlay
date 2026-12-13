# 手顺与双臂实验

[慢星、补尾与回正的 39 张实谱对照](../../reports/technique-study/preparation.md) · [滑轨收尾与双手接力的 35 张实谱对照](../../reports/technique-study/handlab.md)

[真人手元、双滑分手与 15 张高难谱复测](../../reports/technique-study/player-methods.md) · [双手与单手回放对照](dual_slides.py)

[外键落指、离屏换位和高速引导的复测与复现](../../reports/technique-study/passages.md) · [高速短谱生成与手顺核对](passages.py)

[双押连打与起滑引导的 17 谱复测](../../reports/technique-study/continuity.md) · [实验版验收顺序和已知问题](../../reports/technique-study/trial/README.md) · [逐谱成绩和 3D 对照](../../reports/technique-study/trial/report.md)

## 实验版复测

使用 Python 3.11 以上版本和 .NET 10 SDK。基线目录应包含原研究输出的 `summary.json`、`scan.json`、`micro-baseline.json` 和 `runs/baseline`。如需重建基线，在 `e3f00e5` 的原工作树按下节运行完整实验，使用其新输出目录。两份历史补丁依赖原工作树的源码，实验版直接运行 [evaluate.py](evaluate.py)。

在实验工作树根目录执行下列命令。示例从 Git 读取原工作树路径。如果基线或谱库另存，请替换相应目录。

```powershell
$main = (git worktree list --porcelain | Select-Object -First 1) -replace '^worktree ', ''
$baseline = Join-Path $main 'artifacts/technique-study'
$library = Join-Path $main '.reference/charts/game-extracted'
python -X utf8 research/technique-study/evaluate.py $baseline $library artifacts/evaluation
dotnet test tests/MaiPlay.Tests -c Release
dotnet publish src/MaiPlay/MaiPlay.csproj -c Release -p:PublishProfile=Portable
powershell.exe -NoProfile -File research/technique-study/preview.ps1 -Baseline $baseline -Library $library -Evaluation artifacts/evaluation -Exe artifacts/MaiPlay-latest/MaiPlay.exe -Output artifacts/验收对照
```

测量脚本使用相同的样本和判定器，对照基线的逐音符结果，并用当前渲染模型分别重放两版轨迹。查看 `artifacts/evaluation/report.md` 和 `report.json`。仅复测指定整谱时可在命令末尾加 `--charts 011175-4 011663-4` 并另选输出目录。该方式跳过合成例和摘段，生成完整的验收快捷方式需先跑完整组。

[preview.ps1](preview.ps1) 仅为本机生成快捷方式，使用原谱面和两版日志的绝对路径。命令行 `--preview-at` 以秒指定初始位置，配合 `--input` 和 `--preview-name` 打开只读设置的验收窗口。主程序默认使用 `%LOCALAPPDATA%/MaiPlay` 保存设置，资源从 MaiPlay.dll 旁的 `Assets` 加载。设置了 `MAIPLAY_DATA_DIRECTORY` 时以该变量为准。

## 原研究的复现入口

[研究结论和反例](../../reports/technique-study/README.md) · [本轮统计](../../reports/technique-study/summary.json)

用 Python 3.11 以上版本、Git 和 .NET 10 SDK，从仓库根目录运行。脚本在新的 `artifacts/technique-study-日期-时间-微秒/` 下构建和写报告，不切分支、不写播放器项目、不上传成绩。只运行合成手序和合拍实验时，无需曲库或 3D 模型。

```powershell
python -X utf8 research/technique-study/run.py
```

完整复现需本地转换曲库，以及工作树的 `HandReplay.TrackFor`、`PlayerMotion`、`PlayerModel`、`CharacterMesh`、`SceneCamera` 和 `CabinetModel`。本轮使用开发中的第三人称模型，这些文件未全部进入本轮所用的 Git 提交。完整实验会保留逐谱轨迹，建议预留约 1 GB。

```powershell
python -X utf8 research/technique-study/run.py --library .reference/charts/game-extracted
```

输出目录在运行开始时打印，完成后打印 `summary.json` 路径。每次构建的目录会影响程序集指纹。跨目录复验时核对谱面 SHA-256、片段选择指纹、规则版本、渲染文件指纹和行为结果。原始谱面与回放留在本地。

## 对照组

| 目录 | 修改范围 |
|---|---|
| `baseline` | 当前工作树的 `GameplayHarness` 和 Core |
| `trill` | 副本只应用 [trill.patch](trill.patch)，改变双键交互段内的独立落手成本 |
| `circle` | 副本只应用 [circle.patch](circle.patch)，改变快速外圈的前驱、闲手投影和重落成本 |
| `candidate` | 副本依次应用上面两项。未调整速度上限、接触几何、判定窗口、搜索宽度或核验候选数 |

[run.py](run.py) 只在新建的源文件副本上应用补丁。两份补丁仅供实验，均依赖本轮求解器上下文。更新源码后若应用失败，先复核对应逻辑，再重新生成试验差异。

## 观察口径

- [合成对照](probe/Program.cs) 用 `first=1.003`，相邻音符间隔取 31.25、37.5、50、60、62.5、64、75、100、125 ms。每档八个起点、顺逆两个方向，分别生成八键、九键和十三次邻键交互。对径交互和同键纵连各用八个起点。每版 576 个实例。连续单手要求每个音符均有同手扫键动作，且从首键至末键的所有轨迹帧都保有按钮接触。固定分工要求双键流逐拍严格交替。两者均另报判定。
- 合拍实验在 1、8 键上各放一个半径 0.035 的指尖接触，每次按 25 ms。十二个音符分成六对，比较原时刻和每对中点齐按，整体偏移 −3 到 +3 个逻辑采样。普通 Tap 与 EX 各测五档间隔。该实验只验证当前判定器对给定输入的反应。
- [摘段](excerpts/Program.cs) 从需求时间序列贪心选择没有前段持续占手的纯 Tap。排除同刻、非 Tap 和 101 ms 以上间隔，要求相邻间隔极差小于 1 ms，跳过识别到的双列移动流。取恰好九键的同向闭圈，或至少六键、平均间隔小于 62.5 ms 的固定双键交互。末键可兼作下一段首键。保留 EX、Break、星头与采样相位，平移整数秒，单独重新求解。完整选样指纹在 `selectionHash`。
- [整谱观察](probe/Program.cs) 独立扫描外键，忽略 Slide 起滑，保留星头，遇同刻多头、Hold、Touch 或间隔大于 100 ms 就分开。计算至少八键同向连续邻键、至少六次相邻双键交互，各类内部不重叠。它和摘段的筛选目标不同。同一段可跨求解器内部的多个配置。固定名单含五张红谱、九张紫谱、两张白谱，覆盖用户描述的配置、社区案例和高难衔接。四张另跑单项改动。求解调用 `--plan-human`，退出码 2 的部分解同样纳入比较。
- [双臂检查](arms/Program.cs) 直接调用播放器的 `PlayerMotion.At` 和 `PlayerModel.DrawArm`，用[采样网格](arms/CharacterMesh.cs)复现截面插值、顶点和三角剖分，逐帧检查左右两侧的边是否穿过对侧三角面内部。以 240 Hz 检查首帧到末帧的半开区间，部位可多计，相交采样总数按时刻去重。不保证检出共面、恰好贴边、完全包含和采样间的穿越。只查左右臂及手指之间的相交。
- [离屏回收](arms/RestTrial.cs) 在显示副本上把离屏手的 XY 平滑移向原模型待机位，深度沿用原模型。缓动时长按距离和现有偏好速度推导，短间隙叠加起止两端权重。逐个接触采样检查掌位不变。它不参与判定。3D 路程按判定半径计，速度与相邻采样的速度矢量差按判定半径每秒计。
- [双轨接管](probe/Handoff.cs) 单独变换 `011663-4` 开头两条滑轨。按两掌首次横向反序时刻定位，抬起后沿左右分离的二次曲线进场，落在对方轨道当时的手位。两轨结束后从实际出口衔接各自下一次击打。原方案和十档间隔分别重建 `HandReplay`、整谱 `PlaybackSession`、速度、平面碰撞和 3D 采样。这个实验没有加入求解器。

## 定位复查

`runs/版本/编号-难度/results.json` 有音符、判定、分手与运动诊断，旁边的 `hands.json` 可用于重放。已有接触自然覆盖可能使某音符没有独立分手记录，判断是否漏判要看实际等级。`exchange/400/hands.json` 是 400 ms 双轨交接样本。`arm-probe/renderer` 保存运行时使用的模型文件，`rest.jsonl` 与 `candidate-frozen.jsonl` 对应基线和组合方案的显示对照。

需要重新汇总已完成的运行时，执行 `python -X utf8 research/technique-study/summarize.py 输出目录`。汇总的 `charts[].windows` 中，L、R 为实际分派的左、右手，短横表示缺少独立外键动作。`stable` 仅表示满足上面的手序指标，`cp` 表示这段实际判定全 CP。两者都不能证明真人稳定性。
