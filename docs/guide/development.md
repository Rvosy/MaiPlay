# 开发与离线验证

[文档总览](../README.md) · [播放器使用指南](player.md) · [手顺算法](../HUMAN-PLANNER.md) · [输入格式](../INPUT-REPLAY.md)

## 从源码运行

桌面播放需要 Windows 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。以下 PowerShell 命令从仓库根目录运行。首次构建会还原 NuGet 依赖，判定表、标准路径、触区多边形和示例已经随仓库提供，无需安装 Unity 或下载曲库。

```powershell
dotnet run --project src/MaiPlay -c Release
```

指定歌曲目录、谱面文本或单曲 ZIP 时，将路径放在 `--` 后面。难度编号对应 `&inote_n` 的后缀，常用的 4、5、6 分别是 Expert、Master、Re:Master。

```powershell
dotnet run --project src/MaiPlay -c Release -- samples/HandReplay --difficulty 4
```

并行调试可用 `--launch-profile Player3D`，该配置通过 `MAIPLAY_DATA_DIRECTORY` 隔离设置和 ZIP 缓存。也可以自行将这个环境变量指向独立目录。

## 生成并复查一份手顺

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

示例预期为 14/14 CP、达成率 100.0000%、DX 42/42。单谱求解只有在 `isSolved` 为真时返回 0。部分解或运动检查未通过时返回 2，仍保存轨迹和报告。生成异常返回 1 并写入 `failure.json`。每次用独立的输出目录，避免读到上次的文件。`--plan-human` 与 `--plan` 等价，省略末尾的难度编号时默认选 4。

想核对某一拍，可以让播放器从指定秒数暂停打开。定点预览需要同时传入谱面和包含手部轨迹的日志，不写回日常设置。换谱会解除这份预览日志。

```powershell
dotnet run --project src/MaiPlay -c Release -- samples/HandReplay --difficulty 4 --input artifacts/hand-demo/hands.json --preview-at 8.245 --preview-name "滑轨接尾"
```

## 批量评估

`--batch` 后依次传入难度编号（1～7）、曲库根目录、输出目录。用内置样例就能检查报告格式。

```powershell
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --batch 4 samples artifacts/batch
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --batch 4 samples artifacts/retry artifacts/batch/summary.json
```

工具递归查找 `maidata.txt`，按相对路径保存各曲成绩、错误和缺口，省略完整手部轨迹。`summary.json` 汇总全 CP、部分完成、错误、缺少难度、模型内可执行和已解数量。示例目录中有两首含难度 4，两首缺少该难度。追加旧报告只复查 `partial` 和 `error`，若两者都没有则复查零首。

批量退出码 2 表示存在部分完成或错误。跟单谱不同，全 CP 数和退出码都不能代替 `solved`，还要检查运动诊断。带版本目录和数值定数的歌曲可参与 [Rating 和 B50 统计](../specs/achievement.md#rating-与-b50)。复查子集的 B50 只覆盖本次参与的歌曲。

[MA2 转换](../OFFICIAL-CHARTS.md)和[水鱼评估账号上传](../DIVING-FISH.md)是单独的工具流程，运行播放器和离线报告均不需要上传成绩。

## 构建与测试

```powershell
dotnet build MaiPlay.slnx -c Release
dotnet test tests/MaiPlay.Tests -c Release
python -m unittest discover -s tools -p "test_*.py"
```

- [MaiPlay.Core](../../src/MaiPlay.Core) 负责解析、手顺、输入、判定和计分。[MaiPlay](../../src/MaiPlay) 负责 Avalonia 界面、三维渲染和 Windows 音频输出。
- [行为测试](../../tests/MaiPlay.Tests)使用自带样例。独立的[判定样例](../INPUT-REPLAY.md#运行样例)同时覆盖正确和错误输入。[音频设备检查](../AUDIO.md#验证)需要 Windows 播放设备。
- 外部参考素材放在 `.reference/`。附加检查见[真实谱面](../CHART-COMPATIBILITY.md#历史谱面验证)、[多套皮肤](../SKIN-COMPATIBILITY.md#验证方式)和[整库验收](../OFFICIAL-CHARTS.md#已验证的范围)。这些素材和 `artifacts/` 下的本机产物均由 Git 忽略。

## Windows 便携包

```powershell
dotnet publish src/MaiPlay/MaiPlay.csproj -p:PublishProfile=Portable
```

[发布配置](../../src/MaiPlay/Properties/PublishProfiles/Portable.pubxml)生成包含 .NET 运行时的 Windows x64 目录 `artifacts/MaiPlay-latest/`。若目录已有其他构建产物，先移走旧目录。保留根目录启动器 `MaiPlay.exe`、`app/` 和 `licenses/`。样例位于 `app/samples/`，开发文档和研究记录不随包复制。

### GitHub Actions

在 [Windows 便携包](https://github.com/Rvosy/MaiPlay/actions/workflows/windows.yml) 选择 Run workflow 可运行测试并下载构建产物。手动运行只打包。推送形如 `v1.2.3` 的版本标签时，[工作流](../../.github/workflows/windows.yml)取标签中的版本号构建，检查必需文件并附上当前运行时的许可。测试和打包通过后，发布任务将 `MaiPlay-win-x64.zip` 上传到该标签的 GitHub Release。GitHub 同时提供对应标签的源码。

## 默认资源

程序从 `MaiPlay.dll` 旁的 `Assets/` 读取资源。源码中的 [Assets](../../src/MaiPlay/Assets) 包含 Light2-星鹿皮肤、Woodblock 音效目录 `SFX/`、机台模型 `Models/Cabinet.glb` 和 `Laugh.ogg`。便携包对应 `app/Assets/`。对外分发前请核对[第三方素材权限和归属](../../THIRD-PARTY-NOTICES.md)，保留许可证并提供对应源码。
