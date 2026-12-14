# 从手元到手顺候选

在 14、14+ 中选取 15 张实谱，将实验版 `99cd006` 与 `4af1860` 对照。另用 3 张 Re:MASTER 核对对向双星，单独与 `a4183f2` 比较。保留原判定器、速度上限、手部圆和 240 Hz 采样。样本包含开发期间反复观察的谱面，不能据此估计全库通过率。

## 对向重叠的直星

截图没有曲名。按 4↔8 的两条直线、4+8 复打、2+6 双押的顺序，选取三个相近片段复验。实际动作如下表，时间单位是秒。准备时间从双掌离屏算到下一组中较早的外键落下。

| Re:MASTER | 名义起滑 | 内戳起点 | 回带后离屏 | 下一拍准备时间，毫秒 | 整曲 CP |
|---|---:|---:|---:|---:|---:|
| the EmpErroR | 105.3750 | 105.4350 | 105.4975 | 102.6 → 140.0 | 1057 / 1057 |
| QZKago Requiem | 43.1907 | 43.2507 | 43.3090 | 87.9 → 115.1 | 1172 / 1181 |
| FFT | 107.1667 | 107.2267 | 107.3100 | 138.5 → 190.0 | 944 / 947 |

三处原来都能双 CP，但掌心到达半径 0.269 后又回到 1.0。新版先在中心区两侧减速，转向后掌心只需回到半径 0.458 附近的 B 区，沿用半径 0.19 的普通掌面。掌缘重新压到同侧 A 区，完成来自对面的星。实际碰到哪些区域由传感器映射决定。后续外键不参与这段局部验证。

以 the EmpErroR 的 #814、#816 为例，4→8 与 8→4 各自有独立队列。前者依次检查 A4、B4、C、B8、A8，后者顺序相反。内戳至 105.48463 秒时如果同时离屏，两条都还剩一个区，最终均为 Late Good。保留向外短划，两条在 105.49583 秒清空队列，105.500 秒均为 CP。下一拍 2+6 在 105.6375 秒落下。掌心向外扫到外圈的剩余路程没有必要。

对 QZKago Requiem 的 #377、#379 做相同截断，两轨也由 CP 变为 Late Good。FFT 的 #727、#729 则在转向前就已双 CP。前一段触摸提前推进了两条队列，107.22917 秒已经清空。这一处回带对判定没有贡献。

短回带、纵掌直接收手和完整接力分别验证。前两个动作在同一组模型参数下不必同时成立。慢速滑轨可放慢，避免提前触发尾判。对于 System “Z” 59.18 秒的双直线，后面还有一条扇形，过度回带可能抢判。最终方案在 59.34571 秒离屏，双星和下一条扇形均为 CP。三个截图候选片段均未增加双臂相交采样，整曲逐音符等级也都未变。FFT 在 117.56 秒附近还存在 4 个相交采样。QZKago Requiem 的 108.56 秒星头 #793 前面接的是另一条弧线，没有形成同时起滑的反向直线对，仍然是 Miss。

## 真人动作与候选选择

通过 BBDown 取 [llsama_](https://space.bilibili.com/487195582) 的 6 段公开手元。按低清视频逐帧核对手臂、按钮灯与节拍，录屏时间与谱面时间分别记录。录像能辨别大致分工，不能精确还原传感区输入。这里用观察提炼规则，没有训练模型或把视频手序写入谱面。

| 手元与视频时间 | 观察与推断 | 在谱面中检查的行为 |
|---|---|---|
| [AMAZING MIGHTYYYY!!!!](https://www.bilibili.com/video/BV1uyyWYTEb2/) 54.13–54.80 | 两手从上方靠拢后都进入屏面 | 右手 1、左手 8 复打后同时起滑，避免只分配一条轨 |
| [larva](https://www.bilibili.com/video/BV1N9CBYYE8E/) 103.10–103.77 | 双手向下，再分开接两侧 | 202 BPM，104.1422 秒收手，给 3 和 6 键留出约 53.5 ms |
| [BIRTH](https://www.bilibili.com/video/BV1jucAetETG/) 79.68–80.20、111.30–111.60 | 观察共尾与下一拍回位 | 一手沿公共路径完成多个尾区，另一手留给复打。越过中间键时检查是否提前触发下一拍 |
| [sølips](https://www.bilibili.com/video/BV1pzm9BGEVB/) 34.77–35.90 | 一侧保持复打，另一侧横向移动 | 37.594–37.745 秒，左守 5，右沿 3 到 7 横扫，避开 A5 |
| [System “Z”](https://www.bilibili.com/video/BV1RssfzqEYk/) 8.50–9.83 | 右臂连续转动 | 五颗错时起滑的圆轨在重叠时间同向同位，一手连续转约一圈半即可，整谱用到四次 |
| [Glorious Crown](https://www.bilibili.com/video/BV1MG4izNEVo/) 78.36–79.70 | 左右镜像，只对照分岔时机 | 同头分岔仍逐条核验尾判，避免用一条完成掩盖另一条失误 |

[舞萌简明教程](https://www.bilibili.com/opus/461149354380109054)、[跳区与判定说明](https://www.frkovo.uk/posts/maimai/maimaidx-algo/) 和 [Our Wrenally 手法注记](https://www.bilibili.com/video/BV1Cu411y7Nt/) 提供候选思路。实际可跳区沿用项目的判定表，末区仍须命中。相邻双压、内外同掐和显式跳区路线已通过合成测试，这 15 张实谱的最终方案没有选用这三种独立候选。不能仅凭视频断言用了其中某种手形。

## 分手、判定与 3D 检查

15 张合计 14,932 个音符，已解 7 → 15，非 CP 31 → 0，缺口 27 → 0。两版平面手部圆碰撞和超速均为 0。按实际起滑时刻分组，181 对普通双轨中双 CP 从 169 增至 181。双手有重叠划动的从 146 增至 170，余下 11 对为双手错峰。另有 1 组含扇形的同起轨道，从未全 CP 变为全 CP。

旧版有 5 对只分给一只手，另有 14 对至少一轨没有独立动作。新版这两项均为 0。只保留一侧输入仍可双 CP 的从 10 对减至 2 对，分别是 BIRTH 76.534 秒和 sølips 99.196 秒。后者有两条完全相同的轨道。可由一手过判和实际只用一手是两个不同的指标。

AMAZING 55.784 秒的 #495、#497 是 1s5 与 8z4。旧版仅安排左手，删去右手输入仍双 CP。新版左右手于 55.8438 秒同时起滑，55.9875 秒两轨均 CP。单独留下左手或右手都无法完成这两轨。49.0–49.7、51.0–51.6、55.4–56.15 和 130.7–131.0 秒两版 3D 相交采样均为零。130.8 秒早期换位问题见[上一组实验](passages.md)。

| 谱面编号 | 曲名 | 定数 | 音符 | 旧非 CP | 3D 相交采样 | 其中双手都接触机台 |
|---|---|---:|---:|---:|---:|---:|
| 000143-5 | Fragrance | 14.2 | 655 | 0 | 19 → 19 | 8 → 8 |
| 000239-6 | System “Z” | 14.2 | 753 | 17 | 864 → 340 | 465 → 29 |
| 000363-5 | Oshama Scramble! | 14.5 | 1111 | 0 | 307 → 305 | 22 → 22 |
| 000381-5 | B.B.K.K.B.K.K. | 14.0 | 904 | 0 | 397 → 399 | 47 → 51 |
| 000456-5 | Glorious Crown | 14.8 | 1150 | 1 | 222 → 220 | 0 → 0 |
| 000462-5 | 7thSense | 14.4 | 859 | 1 | 299 → 305 | 80 → 93 |
| 000496-5 | AMAZING MIGHTYYYY!!!! | 14.7 | 1126 | 0 | 497 → 394 | 12 → 3 |
| 000571-5 | Our Wrenally | 14.8 | 999 | 0 | 272 → 272 | 114 → 114 |
| 000689-5 | Credits | 14.6 | 733 | 0 | 263 → 263 | 17 → 17 |
| 000746-5 | larva | 14.8 | 1173 | 1 | 346 → 237 | 23 → 5 |
| 000799-5 | QZKago Requiem | 14.8 | 1105 | 1 | 430 → 416 | 37 → 37 |
| 000834-5 | PANDORA PARADOXXX | 14.9 | 1309 | 3 | 251 → 239 | 65 → 61 |
| 011106-5 | Valsqotch | 14.7 | 1194 | 0 | 555 → 512 | 157 → 157 |
| 011167-5 | BIRTH | 14.5 | 888 | 2 | 768 → 778 | 286 → 286 |
| 011379-5 | sølips | 14.9 | 973 | 5 | 1103 → 1076 | 150 → 150 |
| 合计 | | | 14932 | 31 | 6593 → 5775 | 1483 → 1033 |

用相同角色按 240 Hz 采样。表内数字是相交采样数，同一次持续相交可占多个采样。BIRTH 的 81.54 秒附近多了 10 个采样，7thSense 在 56.45、56.69 秒出现相交，整曲净增 6 个，B.B.K.K.B.K.K. 在 49.15 秒多 4 个、69.34 秒少 2 个。角色手指朝向与真实接触轮廓仍有差异，平面约束和网格检测都不能证明真人动作可行。

## 复现

使用 Python 3.11 以上、.NET 10 SDK、相同曲库和[样本路径与指纹](../../research/technique-study/player-sample.json)。从本报告所在版本的仓库根目录执行，`$baseline` 指向已检出 `99cd006` 的源码目录，`$lib` 指向含版本子目录的谱库。原始谱面、媒体、凭据和机器路径不入库。

```powershell
$baseline = 'D:/path/to/baseline'
$lib = 'D:/path/to/game-extracted'
$study = 'research/technique-study'
$out = Join-Path $PWD 'artifacts/player-check'
$cases = (Get-Content "$study/player-sample.json" -Raw -Encoding utf8 | ConvertFrom-Json).cases
foreach ($v in 'old','new') {
    $src = if ($v -eq 'old') { $baseline } else { $PWD.Path }
    $app = 'MaiPlay.GameplayHarness'
    dotnet build "$src/tests/$app" -c Release --artifacts-path "$out/$v/build"
    if ($LASTEXITCODE) { throw "构建失败 $v" }
    foreach ($case in $cases) {
        $key = $case.key
        dotnet "$out/$v/build/bin/$app/release/$app.dll" --plan-human (Join-Path $lib $case.path) "$out/$v/runs/$key" $key[-1]
        if ($LASTEXITCODE -notin 0,2) { throw "求解失败 $v $key" }
    }
}
dotnet build "$study/arms" -c Release --artifacts-path "$out/arms"
python -X utf8 "$study/continuity.py" "$out/old/runs" "$out/new/runs" --arm-probe "$out/arms/bin/ArmProbe/release/ArmProbe.dll" --output "$out/continuity.json"
python -X utf8 "$study/dual_slides.py" "$out/old/runs" "$out/new/runs" $lib "$study/player-sample.json" "$out/dual"
dotnet run --project "$study/dual" -c Release -- --matrix "$out/matrix"
dotnet "$out/arms/bin/ArmProbe/release/ArmProbe.dll" "$out/matrix" > "$out/arms.jsonl"
```

[合成实验](../../research/technique-study/dual/Matrix.cs)使用 10 种配置、8 个旋转和 160、185、202、220、250 BPM。400 例全 CP、同步且通过平面检查，120 对对向直线全部短回带，其他配置未使用。15 例在首音 1.003 秒前抬手时出现 3D 相交，首音后未检出。

三个附加片段用同一 Harness 分别运行 `a4183f2` 和 `4af1860`，难度均为 6，曲库编号 000833、000799、000820。以下命令对新版回放做内戳后松手的对照。另两谱的起始轨道 ID 分别为 377 和 727。工具保留整谱输入，只在目标双滑的最内点到离屏时刻之间去掉接触。

```powershell
$chart = (Get-Item -Path "$lib/*/000833_*/maidata.txt").FullName
dotnet "$out/new/build/bin/$app/release/$app.dll" --plan-human $chart "$out/000833-6" 6
dotnet run --project "$study/dual" -c Release -- --cut $chart 6 814 "$out/000833-6"
```

重看手元可在独立媒体目录用 BBDown，下面以其中一个公开视频为例。使用本机解码逐帧检查，视频时间受剪辑、设备录制延迟和帧率影响。

```powershell
BBDown https://www.bilibili.com/video/BV1uyyWYTEb2/ --interactive false --skip-cover --skip-subtitle --force-http false --video-only --video-ascending -q "360P 流畅,480P 清晰" -p 1
```

## 连扫、预划与锁手对照

以 `8e011be` 为基线，用同一批 226 张 14、85 张 14+ 和 3 张 15 分别运行 `--plan-human`，再用各自版本的角色姿势驱动 [ArmProbe](../../research/technique-study/arms)。下表只列看过的重点窗口。录像时间与谱面时间均以秒为单位，视频用于辨认大致分工，实际命中和区队列由回放核验。

| 录像与视频时间 | 观察 | 对应的谱面动作 |
|---|---|---|
| [如龙扫教学](https://www.bilibili.com/video/BV1NCkLBtEcY/?t=97) 97、[三扫如龙讲解](https://www.bilibili.com/video/BV1oV51z3EXf/?t=98) 98–100.6、[Regulus](https://www.bilibili.com/video/BV1365J6mE1n/?t=88) 88.5–89.95 | 教学能看到单手整扫和分段处理两种选择 | 87.170 起右手 2345、左手 3456。88.585 的 5432、91.415 的 7812 都保留四键，后者由右手接 2 长按 |
| [Re:Unknown X](https://www.bilibili.com/video/BV1D2nbzKE9x/?t=129) 129.6–151 | 三键为一组交替，接一条长扫 | 123.789 起左 765、右 876、左 187、右 218、左 3218765 |
| [Sage](https://www.bilibili.com/video/BV1oHyrBsE5d/?t=30) 30.97–31.7 | 右手顺右侧快速下扫 | 34.371 起右手连扫 1234 |
| [系ぎて 白谱](https://www.bilibili.com/video/BV1WJPie6EuC/?t=112) 112.32–117.5 | 两手迅速划过镜像回环，等拍再接尾 | 114.974–115.470 预划两轨，119.207 再入屏补尾 |
| [Straight into the lights](https://www.bilibili.com/video/BV1H4Q6BmEXX/?t=65) 65.18–69.5 | 左掌守 C，右手沿多段轨道划到折点后离屏 | 69.333–70.133 右手预划。72.000 右手守下一根 C，73.800 左手补尾 |
| [エータ・ベータ・イータ](https://www.bilibili.com/video/BV1gRs5zuEEC/?t=51) 51.7–60.6 | 一手守 C，另一手绕圈 | 52.90–56.77 和 58.065–60.645 的双臂网格相交采样分别从 314、242 降到 0 |
| [False Amber](https://www.bilibili.com/video/BV1XwMz6XEh5/?t=27) 27.5–28.45 | 左掌沿外圈连续扫过 | 13.636 起左掌沿 D/A 圈连扫，14.318 接末拍触区组 |

按配置识别结果，去掉首尾双押中不参与扫动的另一键。同侧快扫取全部落在 1–4 或 5–8 的同向相邻串，至少三键，每步至多 100 毫秒。如龙扫另按每四键一组统计。整串须同手，且第二键起每颗都续接前一键。同侧快扫从 2,206/2,603 增至 2,603/2,603，如龙扫从 23/29 增至 29/29。此范围不含所有跨侧扫或未识别片段。

两版逐音符判定等级一致，均解出 294/314 张，20 张未解谱均为 14。按 240 Hz 检查两臂渲染三角面，含手指的相交采样从 79,531 降至 11,828。312 张减少，2 张持平。持续相交会跨多个采样，另有 2,340 个原先未相交的时刻出现相交。峰值转身角从 27.48° 降至 12.43°。按各谱采样数加权，掌心相邻采样速度变化的均方根从 1.486 降至 1.131，肘部从 1.188 降至 0.948。数值使用角色场景坐标，不能代替真人动作测量。
