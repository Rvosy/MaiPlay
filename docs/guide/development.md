# 开发与离线验证

[文档总览](../README.md) · [播放器使用指南](player.md) · [手顺算法](../HUMAN-PLANNER.md) · [输入格式](../INPUT-REPLAY.md)

## 源码运行

桌面播放需要 Windows 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。以下 PowerShell 命令从仓库根目录运行。首次构建会还原 NuGet 依赖，判定表、标准路径、触区多边形和示例已经随仓库提供，无需安装 Unity 或下载曲库。

```powershell
dotnet run --project src/MaiPlay -c Release
```

指定歌曲目录、谱面文本或单曲 ZIP 时，将路径放在 `--` 后面。难度编号对应 `&inote_n` 的后缀，常用的 4、5、6 分别是 Expert、Master、Re:Master。

```powershell
dotnet run --project src/MaiPlay -c Release -- samples/HandReplay --difficulty 4
```

并行调试可用 `--launch-profile Player3D`，该配置通过 `MAIPLAY_DATA_DIRECTORY` 隔离设置和 ZIP 缓存。也可以自行将这个环境变量指向独立目录。

## 手顺导出与复查

桌面端的「计算手顺」和命令行都使用 [HumanPlanner](../HUMAN-PLANNER.md)。以下两条命令先把示例的手顺写入新目录，再从文件读回并重新判定。离线工具读取目录或文本，ZIP 需要先解压。

```powershell
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --plan samples/HandReplay artifacts/hand-demo 4
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- samples/HandReplay artifacts/hand-demo/hands.json artifacts/hand-demo/replay.json
```

| 输出 | 用途 |
| --- | --- |
| `hands.json` | 只含回放所需的输入数据，可从播放器「设置 → 判定与诊断」加载 |
| `results.json` | 求解报告，检查 `strokes` 分手、`gaps` 缺口、`results` 逐音判定和 `diagnostics` 运动指标 |
| `replay.json` | 第二条命令对谱面中每个难度重放同一份输入的结果。多难度歌曲要核对 `Difficulty` |

示例应有 14 个 Critical Perfect，DX 分 42/42。谱面没有 Break，达成率理论值为 100.0000%。单谱求解只有在 `isSolved` 为真时返回 0。部分解或运动检查未通过时返回 2，仍保存轨迹和报告。生成异常返回 1 并写入 `failure.json`。每次用独立的输出目录，避免读到上次的文件。`--plan-human` 与 `--plan` 等价，省略末尾的难度编号时默认选 4。

定点预览会打开播放器，暂停在指定时刻。启动时须同时提供谱面和包含手部轨迹的日志。预览不会改动已保存的设置，切换谱面后自动卸载预览日志。

```powershell
dotnet run --project src/MaiPlay -c Release -- samples/HandReplay --difficulty 4 --input artifacts/hand-demo/hands.json --preview-at 8.245 --preview-name "补星尾"
```

## 手顺回归

改动 `HumanPlanner` 时，先跑配置测试，再对照经过复核的整曲手顺。已有本机基线时，从仓库根目录运行以下命令。

```sh
dotnet test tests/MaiPlay.Tests -c Release
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --regress artifacts/regression/high
```

第二条命令重新求解清单里的每张谱，包含上次已经解出的谱面。终端打印本次结果目录，默认在 `artifacts/regression/` 下按时间新建。先看 `report.md` 中的回退和变化段，再看对应的两版回放。逐谱先导出 `hands.json`，由播放器的输入日志入口重新读回，整曲重判并核对所有最终判定和成绩。即使整曲未解也会保留逐音结果。

### 首次建立基线

在要保留的版本上运行 `--baseline 清单 曲库 新目录`。基线只记录实际结果，允许存在已知失分。外部曲库使用[转换后的歌曲目录](../OFFICIAL-CHARTS.md)，只有内置示例时可以单独执行前两行。

```sh
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --baseline tests/HandRegression/samples.json samples artifacts/regression/samples
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --regress artifacts/regression/samples
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --baseline tests/HandRegression/high.json .reference/charts/game-extracted artifacts/regression/high
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --baseline tests/HandRegression/slide-pairs.json .reference/charts/game-extracted artifacts/regression/slide-pairs
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --baseline tests/HandRegression/pose-study.json .reference/charts/game-extracted artifacts/regression/pose-study
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --baseline tests/HandRegression/mixed-rhythm.json .reference/charts/game-extracted artifacts/regression/mixed-rhythm
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --baseline tests/HandRegression/holdout.json .reference/charts/game-extracted artifacts/regression/holdout
```

| 清单 | 何时运行 | 覆盖范围 |
|---|---|---|
| [samples.json](../../tests/HandRegression/samples.json) | 日常测试 | 5 张内置谱面。测试自动核对导出、重判、已解和慢星换手。跨版本对照用保存的基线。 |
| [high.json](../../tests/HandRegression/high.json) | 每次改手顺 | [高难实谱研究](../../reports/technique-study/alternation.md)的 110 张谱和《殿ッ！？ご乱心！？》Master，共 111 张。另检查逐音交互、连续三角、四键如龙扫和对拍。 |
| [slide-pairs.json](../../tests/HandRegression/slide-pairs.json) | 修改双星预处理或分页时 | 4 张实谱，包含反向整圈、错开起点和多组连发。用 `--regress artifacts/regression/slide-pairs` 对照。复看《天火明命》Master 29.03 秒和 113.61 秒两组相连双星，检查两手同拍起滑、分侧接尾和下一拍双押。另查高难组《VERTeX》的 B 区和《怒槌》的互换起尾长弧。 |
| [pose-study.json](../../tests/HandRegression/pose-study.json) | 每次改手顺 | 4 张从留出集移入的姿势样本，包含《Ragnarok》Master 78.26 秒错拍起滑的双回环。用 `--regress artifacts/regression/pose-study` 对照。 |
| [mixed-rhythm.json](../../tests/HandRegression/mixed-rhythm.json) | 每次改手顺 | 《Dazzle hop》Master。用 `--regress artifacts/regression/mixed-rhythm` 核对 31 秒和 103 秒起的[外键与 Touch 协调段](../../reports/technique-study/mixed-rhythm.md)，复看上方换手、同键回弹和下方借手。 |
| [holdout.json](../../tests/HandRegression/holdout.json) | 阶段验收、发布前 | 12 首独立选曲，覆盖 Basic 至 Master，与高难组和姿势样本无同曲。用 `--regress artifacts/regression/holdout` 单独报告。 |

复看《Alea jacta est!》Re:Master 90.74 秒的双回环和 114.81 秒起的交互。右手从 1 接 8，再按住 7，左手从 5 接 4，再按住 3。松手后原位起扫，检查双手在半圈处打开，并能在收尾后接回 7 的纵连。对照[整曲验收记录](../../reports/technique-study/paired-rotation.md)。

复看高难组《System “Z”》Master 12.65 秒的双弧，右手从 1 划到 4，左手从 5 划到 8，中途各沿原轨。13.98 秒起的三角换边时继续交互。《End Time》Master 100 秒双押后，左手从 8 连扫到 4，右手在 1 接下一组，复看到 101.33 秒的交互起拍。

留出组用于观察改动能否迁移。选曲避开高难组和已有手元研究中的案例，历史扫描可能已经接触这些谱面。若根据某张留出谱调整算法，把它移入回归集，另选未用于调试的谱面补位。小样本不能代表整库。

### 更新转换曲库

先备份现有谱面和基线，核对播放器与回归目录中的 `maidata.txt`，再运行[整库验收](../OFFICIAL-CHARTS.md#验收范围)。同名歌曲的 `report.json` 统计相同，也可能使用不同的连接 Slide 时长。

源文件指纹变化后，用原基线的求解器和原清单在新曲库上另建基线。先核对同一求解器换库后的失分、缺口和手顺，再用待测版本对照新基线。保留旧数据和失败案例，勿改写快照中的指纹。多轮调整结束后，另对照本轮开始前的版本，检查各次修改叠加后的变化。

### 怎样读报告

- `report.md` 按音符编号列出谱面时间、键位、原手顺、当前手顺和判定。相邻编号的打法变化合为一处。分手、外键与内屏、扫键前驱、接触段中点手型、接触覆盖和一笔画接缝分别比较。起止时刻移动至少一个 240 Hz 采样时单列时机变化。扫键带判、对拍第二音和 Touch 组判可能没有独立动作，缺口以回放和求解诊断为准。
- 变化谱面和有失分的谱面附带定点预览命令。在两个终端分别设置 `at` 并运行各自的预览命令，复看前后衔接。路程、峰速、单手每秒动作峰值、反转次数、交叉时长和三维姿势重叠用于筛选可疑段落。三维重叠列给出采样数和首次出现的秒数，反映近似姿势，不能当作网格相交次数或人体极限。并行耗时仅供参考。
- `report.json` 供程序读取，逐谱有前后指标、各音变化、现存失分和失败原因。`谱号-难度/snapshot.json` 保存完整动作和逐音判定。原始判定枚举 `Perfect` 对应界面的 Critical Perfect，详见[判定与计分](../specs/achievement.md)。`run.json` 记录路径、清单、规则、运动参数和程序集指纹。谱面正文、手部日志和含本机路径的报告留在本机。

| 退出码 | 含义 |
|---|---|
| 0 | 运行完整，未检出回退或指定打法失效。仍可能有已知失分和需要复看的打法变化。 |
| 1 | 运行不完整或基线不可比。如缺谱、重名、源文件变化、音符身份变化、规则或运动尺度不一致、回放异常。逐谱异常不会阻止其他谱面运行。 |
| 2 | 判定降级、出现新缺口、已解或可执行状态丢失、DX 分或达成率下降、碰撞次数或时长增加、超速段增多，或指定打法检查失败。不同位置的改善与回退分别列出。 |

### 维护清单和基线

清单是 JSON 数组。`song` 填歌曲目录名，转换曲库的 `六位谱号_曲名` 目录填六位谱号。每项指定一个 `difficulty`。例如以下条目要求这一段逐音交替，允许交换起手。

```json
[
  {"song": "000803", "difficulty": 6, "checks": [{"kind": "Alternating", "first": 476, "last": 488}]}
]
```

`checks` 可省略。编号从 0 开始，含首尾，整段须保持 Critical Perfect。`Alternating` 检查独立击打交互，`PalmPairs` 检查两音一掌且逐掌换手，`FourKeySweeps` 检查两手各扫四键并在中间双押交接，`SlideHandoff` 检查同一条 Slide 离屏后由另一手收尾。只保护经过复核的行为，其他打法保留变化明细。谱号、编号和检查项只在离线工具中使用。

对照命令支持 `--regress 基线目录 新结果目录 清单.json 曲库目录`，可用于另一工作树或曲库迁移。省略最后两项时沿用基线记录的位置。原始目录不会被覆盖。复核通过后可直接将本次结果目录作为下次基线。增删曲目或移除保护项时，先用原清单完成对照，再在认可的版本上为新清单建立新基线。不要在修改后用同一版本临时生成的基线判断改动是否退步。

## 批量评估

`--batch` 后依次传入难度编号（1～7）、曲库根目录、输出目录。以下命令用内置示例生成报告，再复查其中未完成或出错的谱面。

```powershell
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --batch 4 samples artifacts/batch
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --batch 4 samples artifacts/retry artifacts/batch/summary.json
```

工具递归查找 `maidata.txt`，按相对路径保存各曲成绩、错误和缺口，省略完整手部轨迹。`summary.json` 用 `dxScoreMaxCount` 统计 DX 分达到理论值的谱面数，`criticalPerfectCount` 和 `perfectCount` 分别统计 Critical Perfect 和 Perfect。`nonCriticalPerfectCount` 统计所有没拿到 Critical Perfect 的音符，包含 Perfect。逐谱状态 `dx-score-max` 表示 DX 分达到理论值，`partial` 也可能打出 AP 或 AP+，具体见[求解报告](../HUMAN-PLANNER.md#求解报告)。示例目录中有两首歌提供难度 4，另两首没有。指定旧报告时，工具只复查 `partial` 和 `error` 两类记录。如果两类记录都为空，工具会跳过所有歌曲。

批量评估中，只要有谱面未完成或出错，工具就会返回 2。判断已解数量要查看 `solved` 和运动诊断。退出码和 DX 分都无法反映动作是否超速或双手是否碰撞。带版本目录和数值定数的歌曲可参与 [Rating 和 B50 统计](../specs/achievement.md#rating-与-b50)。复查子集的 B50 只覆盖本次参与的歌曲。

[MA2 转换](../OFFICIAL-CHARTS.md)和[水鱼查分器成绩上传](../DIVING-FISH.md)各有独立工具。使用播放器和生成离线报告都无需上传成绩。

## 构建与测试

安装 .NET 10 SDK 和 Python 3.11 或以上版本。NuGet 版本统一写在 [Directory.Packages.props](../../Directory.Packages.props)，各项目只声明用到的包。Avalonia 桌面端与无头测试共用同一个版本号。

```powershell
dotnet build MaiPlay.slnx -c Release
dotnet test tests/MaiPlay.Tests -c Release --no-build
python -m unittest discover -s tools -p "test_*.py"
```

| 改动范围 | 源码入口 | 对应测试 |
| --- | --- | --- |
| 谱面解析、路径与镜像 | [Charts](../../src/MaiPlay.Core/Charts) | [Charts](../../tests/MaiPlay.Tests/Charts) |
| 输入、触区和手部日志 | [Input](../../src/MaiPlay.Core/Input) | [Input](../../tests/MaiPlay.Tests/Input) |
| 逐音判定、达成率和 Rating | [Gameplay](../../src/MaiPlay.Core/Gameplay) | [Gameplay](../../tests/MaiPlay.Tests/Gameplay) |
| 机台坐标、手位和运动限制 | [Motion](../../src/MaiPlay.Core/Motion) | [Motion](../../tests/MaiPlay.Tests/Motion) |
| 手顺求解、搜索和各类打法 | [Planning](../../src/MaiPlay.Core/Planning) | [Planning](../../tests/MaiPlay.Tests/Planning) |
| 窗口、渲染和音效 | [MaiPlay](../../src/MaiPlay) | [Desktop](../../tests/MaiPlay.Tests/Desktop) |
| 导出、回放和批量评估 | [GameplayHarness](../../tests/MaiPlay.GameplayHarness) | [Harness](../../tests/MaiPlay.Tests/Harness) |

局部修改可以按测试类或分类复查。桌面测试用 Avalonia Headless 加载真实样式和默认皮肤，硬件输出另按[音频设备检查](../AUDIO.md#验证)在 Windows 上验证。

```powershell
dotnet test tests/MaiPlay.Tests -c Release --filter FullyQualifiedName~HumanSweepPlanningTests
dotnet test tests/MaiPlay.Tests -c Release --filter Category=Desktop
dotnet test tests/MaiPlay.Tests -c Release --filter FullyQualifiedName~GameplayHarnessTests
```

手顺回归用例从实际轨迹重建输入，逐音核对判定和成绩。新增用例优先保留能复现问题的最短谱面。判定时间窗和标准 Slide 模板按规则逐项验证，整谱求解按速度、方向、起键和采样相位选取代表组合。改动共享行为后运行完整测试，并按[手顺导出与复查](#手顺导出与复查)检查轨迹、运动约束和已解状态。

精简用例时，可在改动前后用相同的素材和构建配置运行 [Coverlet](https://github.com/coverlet-coverage/coverlet/blob/master/Documentation/GlobalTool.md)。先按上面的命令构建 Release，再执行以下命令。工具只需安装一次。

```powershell
dotnet tool install coverlet.console --version 10.1.1 --tool-path artifacts/coverage-tools
./artifacts/coverage-tools/coverlet tests/MaiPlay.Tests/bin/Release/net10.0/MaiPlay.Tests.dll `
  --target dotnet --targetargs "test tests/MaiPlay.Tests -c Release --no-build" `
  --include '[MaiPlay*]*' --format json --output artifacts/coverage.json
```

对照两份报告，优先检查原来能执行、现在没有命中的分支。若遗漏了独立的判定边界或打法，补一个能验证结果的代表用例。比较测试耗时时单独运行普通测试，排除覆盖率采集的开销。

### 附加验收

[附加验收](../../tests/MaiPlay.Tests/Acceptance)使用本地素材。未提供素材时，对应测试显示为跳过。显式指定目录时，文件缺失或格式错误会使测试失败。

| 验收内容 | 测试筛选条件 | 素材位置 |
| --- | --- | --- |
| [四首真实谱面](../CHART-COMPATIBILITY.md#历史谱面验证) | `Category=ReferenceCharts` | `.reference/acceptance` 或 `MAIPLAY_CHART_FIXTURES` |
| [五套皮肤](../SKIN-COMPATIBILITY.md#验证方式) | `Category=ReferenceSkins` | `.reference/MajdataPlay-Skins` 或 `MAIPLAY_SKIN_FIXTURES` |
| [转换后的整库](../OFFICIAL-CHARTS.md#验收范围) | `Category=OfficialLibrary` | `MAIPLAY_OFFICIAL_CHARTS` 指向含 `report.json` 的目录 |

## Windows 便携包

```powershell
dotnet publish src/MaiPlay/MaiPlay.csproj -p:PublishProfile=Portable
```

[发布配置](../../src/MaiPlay/Properties/PublishProfiles/Portable.pubxml)生成包含 .NET 运行时的 Windows x64 目录 `artifacts/MaiPlay-latest/`。若目录已有其他构建产物，先移走旧目录。保留根目录启动器 `MaiPlay.exe`、`app/` 和 `licenses/`。样例位于 `app/samples/`，开发文档和研究记录不随包复制。

### GitHub Actions

在 [Windows 便携包](https://github.com/Rvosy/MaiPlay/actions/workflows/windows.yml) 页面选择 Run workflow，测试和打包完成后即可下载构建产物。手动运行不会发布新版本。推送形如 `v1.2.3` 的版本标签时，[工作流](../../.github/workflows/windows.yml)取标签中的版本号构建，检查必需文件并附上当前运行时的许可。测试和打包通过后，发布任务将 `MaiPlay-win-x64.zip` 上传到该标签的 GitHub Release。GitHub 同时提供对应标签的源码。

## 默认资源

程序从 `MaiPlay.dll` 旁的 `Assets/` 读取资源。源码中的 [Assets](../../src/MaiPlay/Assets) 包含 Light2-星鹿皮肤、SDEZ166 默认音效目录 `SFX/`、机台模型 `Models/Cabinet.glb` 和 `Laugh.ogg`。便携包对应 `app/Assets/`。对外分发前请核对[第三方素材权限和归属](../../THIRD-PARTY-NOTICES.md)，保留许可证并提供对应源码。
