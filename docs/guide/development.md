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

程序从 `MaiPlay.dll` 旁的 `Assets/` 读取资源。源码中的 [Assets](../../src/MaiPlay/Assets) 包含 Light2-星鹿皮肤、Woodblock 音效目录 `SFX/`、机台模型 `Models/Cabinet.glb` 和 `Laugh.ogg`。便携包对应 `app/Assets/`。对外分发前请核对[第三方素材权限和归属](../../THIRD-PARTY-NOTICES.md)，保留许可证并提供对应源码。
