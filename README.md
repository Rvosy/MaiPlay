# MaiPlay

Windows 本地 Simai 游玩器。C# / .NET 10、Avalonia 绘制、NAudio 输出。开发版可为当前谱面求解双手手顺，也可回放时间戳输入日志；两者均通过共享输入状态计算判定。Auto Play 保留理想播放。

## 启动

需要 Windows 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。克隆仓库后，在仓库根目录运行：

```powershell
dotnet run --project src/MaiPlay
```

首次运行会自动还原 NuGet 依赖。源码已包含生成后的判定表、路径和传感多边形，构建不需要 Unity 或 `.reference/` 中的上游仓库。

本机便携版入口为 `artifacts/MaiPlay-latest/MaiPlay.exe`。该目录不随 Git 仓库上传。

将当前源码打包为 Windows x64 便携版：

```powershell
dotnet publish src/MaiPlay/MaiPlay.csproj -p:PublishProfile=Portable
```

输出到 `artifacts/MaiPlay-latest/`，无需安装 .NET。根目录的 `MaiPlay.exe` 是启动入口，`app/` 保存程序、依赖库、运行时和示例资源，`licenses/` 保存许可证和第三方归属；开发文档与研究资料不随便携版打包。请保留整个目录。若输出目录曾使用其他发布方式，请先移走旧目录，避免残留文件混入新包。

打开歌曲目录、`maidata.txt` 或单曲 ZIP：

```powershell
dotnet run --project src/MaiPlay -- "C:\Songs\song.zip"
```

运行包含成功、偏早、偏晚、错区、长音符失败及 Wifi 的手写输入样例：

```powershell
dotnet run --project src/MaiPlay -- samples/Gameplay/maidata.txt --input samples/Gameplay/inputs.json
```

点击播放即可观察结果。样例谱面和配乐由本项目生成。[输入回放指南](docs/INPUT-REPLAY.md) 列出样例操作、JSON 格式、逻辑采样和离线验证命令。

## 默认资源

程序固定从 MaiPlay.dll 旁的 `Assets` 加载 Light2-星鹿音符和 Woodblock 音效。普通 Tap 的 Perfect、Great、Good 使用木块音色。源码构建和便携版发布会复制 `src/MaiPlay/Assets` 下的 `Light2-星鹿`、`SFX`、`Models/Cabinet.glb` 和 `Laugh.ogg`，移动程序时请保留整个目录。

## 使用

- 拖入歌曲目录、`maidata.txt` 或 ZIP，也可通过「打开谱面」选择。首次启动加载手顺示例，以后打开上次的歌曲。选择难度后机台和角色保持待机，点「计算手顺」开始求解，完成后点「播放」。计算中可取消。
- 空格播放或暂停，R 重开。播放栏可选 0.25×～2× 倍速，音高随速度变化。左右键单击移动 1/60 秒。时间轴左键拖动定位、滚轮缩放、右键拖动平移，点「全曲」恢复范围。定位后保持暂停。
- 「设置」集中显示 Tap/Touch 流速、音乐和音效音量及输入诊断。打开时暂停，关闭后仍暂停，由播放按钮继续。
- 时间轴上蓝色和粉色分别表示左右手动作。红线标出未解或误判音符，右侧列表可跳到问题前一秒。右侧实时判定与整曲求解结果分开显示，部分解也能回放。
- 顶部切换 2D、第一人称、第三人称和双视角。默认双视角以第一人称为主，左上角显示左肩近景。拖动小窗顶边移动，拖右下角缩放，双击放大或还原。切换视角保留播放进度和判定。
- 滚轮调整指针所在镜头的距离，第三人称还可左键环绕、右键平移。按住 Shift 微调，单视角双击复位。「设置 → 显示」可调头部跟随、切换第一人称竖屏、选择第三人称机位或隐藏机台。
- 「设置 → 判定与诊断」可加载输入日志或切换 Auto Play。算法游玩优先回放已加载的日志，清空后点「计算手顺」重新求解。Auto Play 仅展示理想判定。
- 含 Break 的谱面达成率从 101% 开始，其余从 100% 开始，实际判定失分后扣减。[计分契约](docs/specs/achievement.md) 说明权重及子档。
- 「设置 → 声音 → 试听打击音」可单独检查音效。加载失败时悬停在播放栏的警告图标上可查看原因。Tap/Touch 流速只改变入场显示。

设置保存在 `%LOCALAPPDATA%\MaiPlay\settings.json`；歌曲 ZIP 缓存在该目录的 `ImportedSongs`。输入日志保留原路径引用。第一颗音符提前入场时，应用添加音频预卷，音乐时间可为负。

并行开发时可用 `dotnet run --project src/MaiPlay --launch-profile Player3D` 启动独立实例，设置和导入缓存放在当前工作树的 `artifacts/player-3d-data`。

## 验证与兼容

```powershell
dotnet build MaiPlay.slnx -c Release
dotnet test tests/MaiPlay.Tests -c Release
dotnet run --project tests/MaiPlay.GameplayHarness -- samples/Gameplay/maidata.txt samples/Gameplay/inputs.json
dotnet run --project tests/MaiPlay.AudioSmoke
```

- [0.2.0 验收记录](docs/GAMEPLAY-VALIDATION.md)
- [谱面、时序与沿轨运动](docs/CHART-COMPATIBILITY.md)
- [官方谱面转换、版本分类与整库验收](docs/OFFICIAL-CHARTS.md)
- [皮肤兼容](docs/SKIN-COMPATIBILITY.md)、[音频](docs/AUDIO.md)
- [上游机制溯源与差异](research/upstream-gameplay.md)
- [文档入口](docs/README.md)

本版不实现 Classic、Mine、自定义轨迹、真人设备、联网和曲库管理。未支持的语法明确报错。手顺求解的范围、验收曲目和未通过片段见[输入回放指南](docs/INPUT-REPLAY.md)。接触模型使用上游传感多边形与独立的按钮近似，未标定实物尺寸或音频硬件延迟；Avalonia 显示也不复刻 Unity 的全部 Shader 与粒子。

## 源码与许可

判定、区队列、传感多边形及标准 Slide 路径直接复用或适配固定 MajdataPlay 源码/数据。MaiPlay 0.2.0 源码按 [GPL-3.0](LICENSE) 提供，发布时同时保留对应源码包。原作者、固定提交和第三方依赖许可见 [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md)。本机便携版含本地素材，素材不适用代码许可证。

## 仓库目录

| 目录 | 内容 |
| --- | --- |
| `src/MaiPlay.Core` | 谱面解析、判定、计分与手顺规划 |
| `src/MaiPlay` | 桌面界面、绘制和音频输出 |
| `tests` | 行为测试、输入回放 Harness 和音频设备检查 |
| `samples` | 原创谱面、合成音乐和输入日志 |
| `tools` | 上游数据提取与官方谱面转换工具 |
| `docs` | 使用指南、行为契约、架构决策和验收记录 |
| `research` | 上游机制溯源与研究记录 |
| `licenses` | 第三方许可证和归属通知 |

`.reference/` 保存本机参考代码、歌曲与皮肤，`artifacts/` 保存构建、发布及验证产物；两者均由 Git 忽略。文档中的历史截图和验证报告路径指向这些本地目录，克隆仓库不会下载对应文件。源码构建和原创样例可独立使用；依赖本地参考素材的附加验证见各项指南。
