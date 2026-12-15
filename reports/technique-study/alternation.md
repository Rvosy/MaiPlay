# 对拍、如龙扫和快速折返

2026-12-14 · 本地开发版与 `d1d5ac3` 对照 · [110 张逐谱数据](alternation.csv) · [求解与约束](../../docs/HUMAN-PLANNER.md)

**《Xaleid◆scopiX》白谱 227.166–229.791 秒的 64 个普通键，现在用左右手交替拍 32 掌。** 第一掌右手拍 2、3，下一掌左手拍 6、5。两只手随后按组移动，最后接中心 Touch。《系ぎて》紫、白各有两组同类配置。三张谱都能全曲 Critical Perfect（CP）。这些对拍段原本就能拿到 CP，改进的是落手方式。白谱原有的失分在别处。

## 从手元看分手

用 BBDown 保存了 [ARALE君](https://space.bilibili.com/82324480) 6 段、[llsama_](https://space.bilibili.com/487195582) 37 段、[临夜i](https://space.bilibili.com/28515992) 15 段 360P 视频，共 58 段。针对失分、折返和网格相交时段抽帧，结合画面讲解核对分手、方向和换位。社区的[术语表](https://gamerch.com/maimai/533406)和[《sølips》攻略](https://gamerch.com/maimai/533999)用于查找配置。视频链接定位录像时间，表中求解结果使用谱面秒数，音符编号从 0 开始。

| 手元与讲解 | 求解结果 |
|---|---|
| [《系ぎて》紫谱](https://www.bilibili.com/video/BV1sCqSY7EpC/?t=128) 128.6–130.6 秒，讲解提示先右倾，盯普通 Tap，张手带到 EX，下一组左倾换手 | 130.8525 和 132.2039 秒各 16 音，分成 8 掌，先右起再左起。每掌同时覆盖两个 A 区。35.59 秒附近的短四连保留原有打法。 |
| [《系ぎて》白谱](https://www.bilibili.com/video/BV1WJPie6EuC/?t=128)和[《Xaleid◆scopiX》白谱](https://www.bilibili.com/video/BV1qgs865ERK/?t=225) 225.4–228.35 秒，双手交替从内圈换位。后者录像末尾有失分 | 白《系ぎて》两组左起、右起，各 8 掌。白《XX》#1854–1917 连续 32 掌，接 #1918。235.166 秒起按住 C，逐指加入 B2 至 B7。 |
| [《Outlaw's Lullaby》教学](https://www.bilibili.com/video/BV1NCkLBtEcY/?t=97)强调盯住双押提示，每手扫足四格 | 99.310–104.897 秒四组共 40 音，起扫手依次为右、左、右、左。持续接触的跨键步数从 0 增至 24，全谱两版均 694/694 CP。《Regulus》《Alea jacta est!》白谱和《Abstruse Dilemma》也能接力完成对应段落。 |
| [《Aegleseeker》](https://www.bilibili.com/video/BV13RWyzoESw/?t=65)讲解使用外键短扫。[《初音ミクの消失》](https://www.bilibili.com/video/BV1hmqxY4E1f/?t=74)即使全 EX 也能扫外键 | 前者 67.692 秒起 128 音拆成 64 次外键短扫，后者 16 音扫 8 次。《Glorious Crown》16 音、《Heavenly Blast》28 音也采用短扫。 |
| [《Cryptarithm》](https://www.bilibili.com/video/BV14yBwByEHG/?t=184)双押接三连扫，[《Latent Kingdom》](https://www.bilibili.com/video/BV1dYPZzSEku/?t=68)一手守键、另一手绕行 | 前者 144.0–144.6 秒一手守 7 或 8，另一手依次扫 123、234、345。《超熊猫的周遊記》130.267–130.930 秒也能接扫。后者 69.888–70.448 秒改从长按内侧通过，#564–568 五个 Miss 消失。 |
| [《零號車輛》](https://www.bilibili.com/video/BV1tRFyzWEbT/?t=128)分组看交互起手和纵连，[《Divide et impera!》](https://www.bilibili.com/video/BV1sg2gBJEHn/?t=191)讲弱起和 6248 出张，[《怒槌》](https://www.bilibili.com/video/BV1XN62Y4ECS/?t=59)示范一手守轴 | 检查快速换键时是否让同手反复折返。《Schwarzschild》白谱 75.638–76.596 秒的 3434242423231 从右手包办改为右起逐音交替，整曲保持 875/875 CP。《怒槌》两段镜像交互保留原来的分手。 |

## 失分和穿模处的手元对照

下表把录像里看得出的动作和求解器采用的近似分开。手元时间来自播放器，可能受剪辑、前奏和镜像设置影响。个别配置还用其他玩家的 AP 录像交叉核对。

| 录像里的动作 | 应用到同类配置的规则与实谱结果 |
|---|---|
| 《XX》紫谱[临夜i 的字幕](https://www.bilibili.com/video/BV13vH46SEqx/?t=319)建议 32 分扫加 Touch 从 8 号起，[llsama_](https://www.bilibili.com/video/BV1PQ4t6xEYS/?t=251)两掌同时沿屏内向下扫。 | 253.833–253.958 秒左右手沿 E8→E5、E1→E4 分扫。掌面沿半径展开，指端覆盖 A 区，再分别回 5 和 1 压长条。原来 4 个非 CP 消除，整曲 2181/2181。 |
| 《PANDORA PARADOXXX》白谱[连击录像](https://www.bilibili.com/video/BV1Jw4m1e7QW/?t=141)和另两段 AP [视角一](https://www.bilibili.com/video/BV1sw4m1C7pn/?t=156)、[视角二](https://www.bilibili.com/video/BV1KSCWzuER1/?t=164)，两侧分扫后一起回右上。[《チューリングの跡》实拍](https://www.bilibili.com/video/BV1GNUhBcEaJ/?t=102)与[讲解](https://www.bilibili.com/video/BV1BAsjzQE7L/?t=177)可见提前起扫。 | 143.733–143.867 秒按 `1/8 → 2/7 → 3/6 → 4/5` 收拢，抬手接 `1/2`。全 EX 双扫可在原早窗内启动。《チューリングの跡》104.333–104.361 秒的 6 音从首拍至末拍记谱仅约 28 毫秒，模型从 104.192 秒起用约 169 毫秒扫到末拍。 |
| [《Regulus》教学](https://www.bilibili.com/video/BV1s1WU6gEYk/?t=107)末组拆成两手各两键。还对照了[《Alea jacta est!》白谱](https://www.bilibili.com/video/BV1nMV8ziE3P/?t=52)和[《Abstruse Dilemma》](https://www.bilibili.com/video/BV1WFX1BvEor/?t=142)。 | 如龙扫跨侧收尾时可从末组或倒数第二组开始拆分。《Regulus》91.415 秒左手扫 78，右手接 12 留在 2 长按，左手接 6 和后续 8 长按。[《Abstruse Dilemma》另一段](https://www.bilibili.com/video/BV1WFX1BvEor/?t=124)的 7→1 提早离屏，左手回 7，右手接 1，避免前轨抢掉 #746。 |
| [《渦状銀河のシンフォニエッタ》](https://www.bilibili.com/video/BV1RLu2zcERH/?t=122)左手守 5，右手沿内侧绕回 4 后换手。130.28 秒后又见外圈守键、空手扫内圈。 | 允许扫手在回程抬掌跨过另一手压住的扇区，落到长条后交换职责。B、E 交替出现时保持掌心在 B 圈，掌缘带过 E。 |
| [《ViRTUS》](https://www.bilibili.com/video/BV1VN9JYSEVC/?t=1)两次清完中间再等拍收圈。[《Latent Kingdom》](https://www.bilibili.com/video/BV1dYPZzSEku/?t=138)先等再清中段。[《Aegleseeker》](https://www.bilibili.com/video/BV13RWyzoESw/?t=127)同起点的双圈分左右画。 | 同尾回环分开处理清中段与补尾，在交会处为拇指留出空间。同起镜像 pp/qq 两手各走本侧，已全 CP 的双圈仅在估计的三维重叠减少时替换。 |
| [《mystique as iris》](https://www.bilibili.com/video/BV1wj2WBXEHk/?t=59)一手走 8→4，另一手先处理 A8。[《躯樹の墓守》镜像录像](https://www.bilibili.com/video/BV1pUH6ztEiC/?t=107)两手靠近后仍留在各自一侧。 | 共用直径后才分叉的双轨由一手先走，回 C 后等两个分支拉开再加入第二手。镜像 S/Z 在交点换轨，接住原来提前入滑时丢掉的星头。 |
| [《WiPE OUT MEMORIES》](https://www.bilibili.com/video/BV1C21iBdE1T/?t=114)复打 5 后双手向上推。[《Lia=Fail》](https://www.bilibili.com/video/BV1eDvNzjEU7/?t=130)扇形与直轨一起拉到对侧。 | 双掌从 Wi-Fi 起点带过 B5、C、B1。若有重叠直轨，推至末端 A 区，再分别核对三条扇形队列和直轨。 |
| [《HERA》前段](https://www.bilibili.com/video/BV1f5SjY3E7a/?t=10)一掌划相邻两尾，另一手复打。[末段](https://www.bilibili.com/video/BV1f5SjY3E7a/?t=136)交叉后直接回到本侧。 | 同起同长的双直星可用一掌向两尾中点推，须用这只手的输入单独验证两条星。反向弧接直线时沿两条错开的路径穿心回位。 |
| [《躯樹の墓守》末段](https://www.bilibili.com/video/BV1pUH6ztEiC/?t=126)和[《GIGANTØMAKHIA》](https://www.bilibili.com/video/BV17caDzqEMn/?t=131)扫尾后向对面推。 | 外键扫足末键，再用穿心直星覆盖途经的内点。前者从 3 经 C 到 7，后者带过 B1、C、B5。随后两条同向 q 圈共用中段，入口各自处理，一手先松开，另一手沿内圈继续，最后两侧各自补尾。 |
| 《7 Wonders》[第一视角](https://www.bilibili.com/video/BV1WD9gBqEiW/?t=149)和[另一段 AP](https://www.bilibili.com/video/BV18yP2zCERk/?t=150)一手从右经顶部连续扫到左下。 | 147.5 秒起的 `3218765` 用同手在内屏扫完。实拍看起来是左手，模拟用右手。两者扫向和连续性相同，起手有别。 |

## 持续交叉的手元复核

以下八处在 `71ba042` 里已经全 CP。按连续相交时间排序后，逐段核对录像。相交采样按 240 Hz 测量，箭头左侧为 `71ba042`，右侧为当前版本，时间范围为谱面秒数。视频时间见链接。

| 手元片段 | 真人动作和求解方式 | 谱面时段 | 相交采样 |
|---|---|---:|---:|
| [World’s end BLACKBOX](https://www.bilibili.com/video/BV1JJpv6dEcy/?t=57) | 右掌在内圈画小圈，等拍后一次扫两尾。模型沿 B 圈推进平行折线，58.380–59.115 秒绕行，60.866–61.175 秒再用横掌扫尾。 | 58.21–61.52 | 452 → 0 |
| [躯樹の墓守](https://www.bilibili.com/video/BV1pUH6ztEiC/?t=50) | 镜像录像里一掌推过中间后松手，最后两侧收尾。对向 v 用同一横掌清两条队列，保留末区。 | 52.31–56.40 | 418 → 0 |
| [Abstruse Dilemma](https://www.bilibili.com/video/BV1WFX1BvEor/?t=155) | 一只手沿双星中线推过，等到末段才补两侧。两条不同起点的 S/Z 等拍期间不必一直交叉。 | 156.75–160.84 | 471 → 0 |
| [FFT 白谱](https://www.bilibili.com/video/BV1daVSzDEZk/?t=70) | 真人也用右手守 5，左手从上面跨到 4。保留交叉手序，在两个键面内错开指腹，进出时仍有相交。 | 71.92–73.04 | 264 → 23 |
| [Apollo](https://www.bilibili.com/video/BV13wLtzSEAz/?t=148) | 两圈共用去程。左手走左半圈，右手接回 2 并折返，再接力回到末区。模拟按弧长分配接棒时间，具体换手位置可能与录像相差一个键。 | 149.04–155.35 | 254 → 0 |
| [Our Wrenally](https://www.bilibili.com/video/BV1jt421g7y2/?t=7) | 左手守 1，右手连按 2 并接扫。连打和后续连续扫键一起换手，守键手压到原尾拍。 | 9.00–12.10 | 211 → 0 |
| [IF:U](https://www.bilibili.com/video/BV1hygkzUEyo/?t=113) | 两掌入滑，一手撤走，另一手处理共用环。模拟右掌画完内圈，待两轨各剩一至两区，双掌从两侧收向 8。 | 115.32–117.08 | 303 → 0 |
| [系ぎて 白谱](https://www.bilibili.com/video/BV1WJPie6EuC/?t=121) | 同键交替时手腕分居键面两侧。17 连保留逐指按下和释放事件，落点由指距和键面尺寸推导。 | 124.10–124.79 | 164 → 0 |

相对 `71ba042`，110 张的网格相交采样从 36,584 降到 29,043，减少 20.6%。31 张减少，79 张持平。仍有 11 个在原时刻未相交的新采样，分别位于《Abstruse Dilemma》124.963–125.000 秒、《XX》白谱 85.500–85.517 秒和《VeRForTe αRtE:VEiN》34.775–34.783 秒。其中《XX》是双手离屏时指尖相擦。最长的剩余相交在《False Amber》13.958 秒起，持续约 0.52 秒。

## 什么时候拍，什么时候扫

[对拍识别](../../src/MaiPlay.Core/Planning/Strikes/PalmAlternation.cs)要求相邻两键组成一组，下一组反向，左右手各至少落两次。组间能换位，排除同向转圈、普通两键交互和双押。按默认参数，全段间隔均小于 62.5 毫秒时尝试内屏横掌。有间隔达到 62.5 毫秒、各步仍在 100 毫秒内时尝试交替短扫外键。末组已经连上长扫时保留接缝。候选只读配置、节奏和已有手位，不按曲名、谱号或秒数分支。

白谱普通二音相距约 41.67–42.23 毫秒，超过两个 CP 半窗之和。模型让掌缘先落下，25 毫秒后在同一位置压实整掌，产生两个实际触区边沿。第二音是 EX 时可直接合拍。一次落掌记一次动作，第二音记在覆盖关系中，两颗音仍由原判定器分别结算。**掌缘到整掌的时间是模拟假设**，低清手元只能支持落掌方向和分工，无法量出指尖的接触时差。

[如龙扫识别](../../src/MaiPlay.Core/Planning/PatternAnalyzer.cs)把中间双押同时当作上一手的第四键和下一手的第一键。例如 `1/3,2,3,2/4,3,4,3/5`，一手从 1 扫到 4，另一手先按 3，再重新落在 2 扫到 5。离开键面后回位，避免沿反向扫过无关按键。[快速折返](../../src/MaiPlay.Core/Planning/Strikes/StrikeAlternation.cs)则在慢星和收尾安排好后尝试腾出一手接间拍，检查峰速、总路程、局部估计重叠和整曲判定。

## 同一批谱面的结果（相对 `d1d5ac3`）

覆盖本地全部 85 张 14+ 和 3 张 15，另选 22 张 14 检查相同手法在其他配置上的表现。样本参与了设计与调试。两版逐谱核对音符编号、时间、类型和原文，共 117,566 个音符。通过模型约束且全 CP 的谱面从 93 张增至 110 张，非 CP 音符从 50 个降到 0 个，规划缺口从 44 个降到 0 个。两版均未检出二维手部圆碰撞或超速。

| 等级 | 全 CP 且通过模型约束 | 非 CP 音符 | 规划缺口 | 两步均 ≤62.5 ms 的同手折返 | 双臂及手部网格相交采样 |
|---|---:|---:|---:|---:|---:|
| 14 抽样 22 张 | 20 → 22 | 2 → 0 | 1 → 0 | 0 → 0 | 8,022 → 4,563 |
| 14+ 全部 85 张 | 73 → 85 | 33 → 0 | 31 → 0 | 36 → 0 | 36,169 → 23,313 |
| 15 全部 3 张 | 0 → 3 | 15 → 0 | 12 → 0 | 1 → 0 | 4,027 → 1,167 |

15 的《系ぎて》1400/1400 CP，《XX》2222/2222 CP，《PANDORA PARADOXXX》1342/1342 CP。14+ 中《TiamaT:F minor》《Latent Kingdom》《mystique as iris》分别修复 5、6、4 个非 CP。14 抽样的《HERA》《Abstruse Dilemma》各修复一个。

折返统计按动作实际开始时间排序，取相邻三次同手独立 Tap 击打，排除同拍多押，要求键序 A–B–A 且 A、B 不同。时间阈值作用于两步谱面间隔。放宽至 100 毫秒时，14+ 的同手折返从 131 处降至 68 处。62.5 毫秒内同手连续两击从 288 对降至 157 对。续扫步按有前驱的扫键动作计数。

## 侧身与避让

[角色姿势](../../src/MaiPlay.Core/Motion/PlayerMotion.cs)根据前后各 200 毫秒的手位调整肩髋、侧倾和重心。前臂接近时一侧抬肘、另一侧下沉。短空档允许沿屏面上下绕行。横掌接触前展开手指，侧身时头部小幅跟随。显示动作不改写手部输入。

14+ 的左右投影交叉累计从 838.92 秒升到 844.27 秒。投影交叉时两臂可以前后错开，因此另用 [ArmProbe](../../research/technique-study/arms/Program.cs) 按 240 Hz 检查左右臂与手的三角网格。14+ 的网格相交采样下降 35.5%，其中臂干从 21,704 降到 13,094。白《系ぎて》全曲从 1,164 降至 435，白《XX》从 2,628 降至 537。

110 张合计相交采样从 48,218 降到 29,043，减少 39.8%。连续相交区间从 2,979 降至 2,405。105 张相交采样减少，5 张持平。逐时刻对齐仍有 2,554 个基线未相交、新版相交的采样点。采样数会随重叠持续时间增加，不能直接当成穿模次数。

- 《系ぎて》紫白两张的对拍、《XX》白谱长对拍和《Outlaw's Lullaby》上述四组扫键，片段内两版均为零。
- 《Aegleseeker》129.35–130.78 秒的双圈相交采样从 203 降至 0。《HERA》11.50–12.90 秒和 31.10–32.12 秒从合计 72 降至 0。《XX》紫谱 253.72–254.30 秒从 69 降至 0。
- 《GIGANTØMAKHIA》132.50–132.90 秒的扫尾仍有 5 个相交采样。《渦状銀河のシンフォニエッタ》122–125 秒还有 30 个。检测范围限于两臂与双手，肩肘峰速也可能随避让幅度增加。尚未做全身碰撞、动作捕捉或真人上机验证。

## 复现

按 [CSV](alternation.csv) 中的谱号和难度编号，分别在基线与当前源码运行以下命令。紫谱用 5，白谱用 6，输出到不同目录。未解谱的求解命令返回 2，仍会生成结果。

```sh
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --plan-human "歌曲目录" "输出目录" 5
dotnet run --project research/technique-study/arms -c Release -- "输出目录/hands.json"
```

从 `results.json` 读取判定、动作和运动指标，从探针的 `current` 读取网格相交数据。超过 16 MiB 的日志在临时目录去除 JSON 空白，反序列化核对等值后交给探针。原始谱面与判定窗口保持不变。
