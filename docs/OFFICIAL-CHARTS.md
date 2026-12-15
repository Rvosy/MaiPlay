# 官方谱面转换与验收

MaiPlay 读取 Simai 歌曲目录，其中 `maidata.txt` 保存各难度的谱面，`track.ogg` 保存音乐。播放器无法直接读取游戏资源包，官方 MA2 谱面需先用本地工具转换。

## 转换后的目录结构

以下以 `.reference/charts/game-extracted/` 为输出目录，按 `Music.xml` 的 `AddVersion/id` 和 `AddVersion/str` 分类，歌曲目录包含编号和标题。例如：

```text
24_PRiSMPLUS/
  011820_Xaleid◆scopiX/
    maidata.txt
    track.ogg
```

同一版本编号的名称缺失时，使用其他歌曲记录中该编号的名称。歌曲的归属版本不等于某个追加难度的上线版本。标准谱和 DX 谱保留各自的歌曲编号。

宴会谱不纳入曲库。`report.json` 记录每个转换结果、版本、原文件路径和失败原因；`audio-report.json` 记录音乐来源。全部素材位于 Git 忽略的 `.reference/` 内，不进入源码或发布目录。

在播放器中用「打开歌曲目录」选择具体歌曲目录。也可运行：

```powershell
dotnet run --project src/MaiPlay -- ".reference/charts/game-extracted/24_PRiSMPLUS/011820_Xaleid◆scopiX"
```

MA2 的 CN 连接段按顺序拼成一条轨迹，只在末尾写一次等待与总移动时长。播放器按整条轨迹的采样间隔分配时间。自行编写的 Simai 逐段时长仍然生效。已有的逐段转换文件需要从原始 MA2 重新转换，更新前保留手改谱面。

## MA2 转换

输入目录为本地的 `Sinmai_Data/StreamingAssets`。`A000/music/musicXXXXXX` 下的 `Music.xml` 描述歌曲和难度，同目录的 `.ma2` 保存音符；`A003` 是另一个资源层。音乐在资源层的 `SoundData` 中，通过 `Music.xml` 的 `cueName/id` 关联。不能直接用 DX 谱的歌曲编号猜音乐编号。

谱面转换需要 Python 3.11 或更高版本。[曲库转换工具](../tools/convert_official_charts.py)负责目录和报告，[MA2 解析器](../tools/ma2.py)负责变速、音符和连接 Slide。要同时[转换音乐](../tools/decode_official_audio.py)，需要在 PATH 中提供带 `libvorbis` 编码器的 FFmpeg，并下载 [vgmstream CLI](https://github.com/vgmstream/vgmstream/releases)。工具不修改游戏源文件。

```powershell
python tools/convert_official_charts.py `
  "路径\Sinmai_Data\StreamingAssets" `
  ".reference/charts/game-extracted" `
  --decoder ".reference/tools/vgmstream/vgmstream-cli.exe"
```

省略 `--decoder` 只转换谱面。输出目录必须是新目录；`--update` 允许更新已有转换目录中的谱面，不负责清理已删除或变更归属的旧歌曲。多个资源层有相同歌曲编号时，按目录名称排序后选用最后一层。

转换工具在变速处写入 `(BPM)`，包括长按和 Slide 途中的变速。只有起始 BPM 的旧转换文件只能显示起始值。

转换保留 BPM 变化后的实际秒数、Hold 时长、Slide 等待与总移动时长、Break/EX、Touch 区域和烟花标记。生成的 Simai 使用固定秒数间隔，避免节拍细分取整。未知音符命令会写入错误记录并使工具返回失败，不静默丢弃。MA2 的节拍器、场景效果和触摸外观尺寸字段不进入 Simai；这不包括音符位置、时长或判定修饰。

音乐从 AWB 解码后转为 OGG，并完整解码检查。相同音乐只转换一次；歌曲目录中的 `track.ogg` 与 `audio/` 缓存使用本地硬链接，共享磁盘内容。单独复制歌曲目录时，它仍是一份普通音频文件。

重复运行会复用指向同一缓存文件的链接。若 `track.ogg` 已存在且指向其他文件，工具保留该文件并继续处理其他歌曲。链接失败的歌曲列入 `audio-report.json` 的 `unavailableSongs`，具体路径和原因见 `linkErrors`。有歌曲无法关联音乐时命令返回 1。

## 验收范围

历史验收使用本地 `SDEZ166_nobga` 数据，共 27 个版本、1,512 个普通歌曲条目。转换的 6,190 个难度、2,812,385 个音符全部通过 MaiPlay 加载、Auto Play 完整结算及无输入完整 Miss 结算。未逐首人工检查音画，也未证明全部谱面上的任意输入都与机台判定逐帧一致。

`Xaleid◆scopiX` 的 Re:Master 有 46 个 Touch Hold，其中 44 个位于非中心区域：A 区 4 个、B 区 26 个、D 区 4 个、E 区 10 个。当前 Simai 解析、绘制和判定已经保留这些位置。[Touch Hold 判定测试](../tests/MaiPlay.Tests/Gameplay/HeadJudgementTests.cs)覆盖全部 32 个非中心位置的正确区域输入、误触中心、提前松开及重新按住；[默认皮肤渲染](../tests/MaiPlay.Tests/Desktop/Rendering/PlayfieldRenderingTests.cs)和[五套参考皮肤验收](../tests/MaiPlay.Tests/Acceptance/ReferenceSkinTests.cs)共用同一组非中心 Touch Hold。

整库验收需显式指定本地转换目录：

```powershell
$env:MAIPLAY_OFFICIAL_CHARTS = "$PWD\.reference\charts\game-extracted"
dotnet test tests/MaiPlay.Tests --filter Category=OfficialLibrary
```

整库验收会检查 MA2 连接 Slide 是否每条轨道只写一次总时长。同一星头用 `*` 分开的多条轨道分别检查。旧转换文件即使音符总数、自动播放和无输入结算都正确，也可能在接点变速。此项检查只用于官方转换目录，手写 Simai 仍可指定各段时长。

结果写入曲库的 `playback-validation.json`。未设置环境变量时，日常测试不加载整套游戏素材。这里的兼容结论限于上述本地数据，不将未取得的新版本谱面视为已经验证。
