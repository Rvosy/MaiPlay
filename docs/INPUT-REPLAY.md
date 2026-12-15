# 输入日志回放

打开与日志对应的歌曲，选好难度和镜像。在「设置 → 判定与诊断 → 加载输入日志」中选择 JSON 文件，关闭设置后按空格播放。

播放器会按日志中的操作重新判定。右侧的整曲统计和问题列表只在计算手顺后显示。点「计算手顺」可将回放切换到新生成的手顺。

| 示例文件 | 回放内容 |
| --- | --- |
| [hands.json](../samples/HandReplay/hands.json) | 手位、动作、触区和判定。配套歌曲为 [HandReplay](../samples/HandReplay) |
| [inputs.json](../samples/Gameplay/inputs.json) | 外键和触区的按下、释放，包含有意打错的操作。配套歌曲为 [Gameplay](../samples/Gameplay) |
| [contacts.json](../samples/Gameplay/contacts.json) | 接触位置、半径和多来源重叠，配合 Gameplay 使用 |

只有 `hands` 记录左右手。单纯的触区输入无法还原手势。导入离线求解结果时请选择 `hands.json`，求解报告 `results.json` 不能当作输入。生成文件和定点预览见[开发指南](guide/development.md#手顺导出与复查)。

## 判定示例

从源码运行时，在仓库根目录执行以下命令。

```powershell
dotnet run --project src/MaiPlay -- samples/Gameplay/maidata.txt --input samples/Gameplay/inputs.json
```

在 Windows 便携包根目录运行以下命令。

```powershell
.\MaiPlay.exe app/samples/Gameplay/maidata.txt --input app/samples/Gameplay/inputs.json
```

`--input` 会自动切换到算法游玩模式。表中时间从音乐起点算起，单位为秒。

| 时间 | 操作与预期行为 |
|---|---|
| 1.000 | 按钮 1，Critical Perfect |
| 1.925 | 按钮 2，提前 75 ms，Fast Great 2nd |
| 3.125 | 按钮 3，延后 125 ms，Late Good |
| 4.000 | 错按按钮 5，按钮 4 的 Tap 到期 Miss |
| 5.025 | Break 5，Late Perfect 2nd，扣 Break 额外分 |
| 5.875 | EX 6，有效窗口内提升为 Critical Perfect |
| 7.000～8.400 | Hold 7 保持到有效体区结束，Critical Perfect |
| 9.200 | A1 Touch，Late Perfect 3rd |
| 10.000 | B1 Touch，Critical Perfect |
| 10.700～11.400 | C 过早按住，没有新的按下边沿，11 秒的 Touch Miss |
| 12.000～13.500 | C TouchHold 成功 |
| 14.000～14.850 | 星头和 `1-5` 分别接收按钮与传感区输入，轨道成功 |
| 17.000 | 第二条 Slide 只打头，错误区域不能推进轨道，轨道 Miss |
| 20.000～20.200 | Hold 打头后过早放开，最终降为 Good |
| 22.000 | A2、B2 成功后，相邻组 C 继承判定 |
| 25.000～25.850 | Wifi 三路分别完成，整体成功 |

设置 → 判定与诊断可以加载或清空 JSON，并查看最近输入、最终判定和 Slide 剩余区。加载和清空都会重新开始。打开设置先暂停，关闭后继续保持暂停。开启传感区显示可检查按钮和各 Touch 区的 ON/OFF。

整首样例应有 18 个成功判定、3 个 Miss、0 个剩余音符，达成率 81.0441%，DX 44/63。详见[离线验证结果](#离线验证结果)。

## 双手回放示例

```powershell
dotnet run --project src/MaiPlay -- samples/HandReplay/maidata.txt --input samples/HandReplay/hands.json
```

示例包含普通击打、双手接双押、Touch、连续星头与换手滑动。首次启动只载入这份谱面，点「计算手顺」即可规划。特殊技巧的手写接触用例保留在 `samples/HandTechniques`，只用于测试接触表达能力。

设置 → 显示提供区域边界与编号、触区亮起、左右手位和运动拖尾四个独立开关，新配置默认全部开启，已有显式关闭的设置继续保留。蓝色实心圆代表左手，红色实心圆代表右手；按下反馈、拖尾和遮挡规则见[显示契约](specs/player-settings.md#二级设置内容)。区域底色读取判定器当前实际输入，两手同时覆盖时分为蓝、红两半。无手部归属的旧日志使用绿色，不根据 `source` 的名称猜测左右手。

手位按日志中的关键帧取样。首帧之前没有手位，最后一帧之后保持该手的释放位置。暂停冻结轨迹，关闭手位或拖尾只影响显示。Auto Play 使用理想判定，不回放日志动作。

## 区域日志

```json
{
  "ruleVersion": "majdata-dc19722-240-v1",
  "events": [
    {"time": 1.0, "channel": "Button", "area": "1", "isDown": true, "source": "left"},
    {"time": 1.1, "channel": "Button", "area": "1", "isDown": false, "source": "left"},
    {"time": 2.0, "channel": "Touch", "area": "C", "isDown": true, "source": "right"},
    {"time": 2.1, "channel": "Touch", "area": "C", "isDown": false, "source": "right"}
  ]
}
```

`time` 是音乐坐标，谱面的 `first` 已加到音符时间上，不应再给日志加第二次偏移。画面偏移只影响播放中的显示，不写进日志。事件按时间升序，同刻保留文件顺序。`source` 默认 `log`；多个来源覆盖同一区时，最后一个来源离开才释放。

按钮区域为 `1`～`8`。Touch 为 `A1`～`A8`、`B1`～`B8`、`C`、`D1`～`D8`、`E1`～`E8`，共 33 区。Tap/星头/Hold 接收对应按钮或 A 区，按钮优先；Touch/TouchHold/Slide 只接收 Touch 通道。按住不会重复产生头判边沿。

日志文件最大 16 MiB。导入时检查时间顺序、通道、区域和规则版本。未知字段也会报错，例如 `noteId` 或 `grade` 不属于输入格式。无效导入保留原会话。

## 逻辑采样

`PlaybackSession` 固定使用 240 Hz，以音乐零点为采样网格。每次处理截至当前采样的全部事件，按下又释放的短脉冲保留 ON 一次，在下一次无覆盖采样变为 OFF。一次采样内，每个通道的每个区域最多消费一个头判边沿；Slide 和长音符体读取共享持续状态。

同次采样依次处理 Tap、Hold、Slide、Touch、TouchHold，同类按谱面时间和 ID 排序。Slide 保留上游先检查上一采样完成状态、再推进本次区域队列的顺序。晚于闭窗口端点的首次采样才判超时。240 Hz 是 MaiPlay 为确定性选择的运行规则；上游的 `1/60` 是时间窗单位，不代表上游固定以 60 Hz 判定。

原始时间戳到有效采样的延迟小于一个逻辑间隔；记录中的判定时间和偏差使用有效采样时间。UI 29/60/144 Hz、一次推进整曲和分次推进使用同一网格。暂停不调用逻辑推进，重开清空输入游标、持续状态和成绩。

## 接触日志与几何

`samples/Gameplay/contacts.json` 演示位置、半径、按下/离屏和两个接触源的重叠。同一日志选择 `events`、`contacts` 或 `hands`，不能混用。

接触位置以传感画布中心为 `(0,0)`，右为正 X，下为正 Y，画布边界为 `[-1,1]`。半径使用同一单位。Touch 多边形直接取自固定 MajdataPlay 的 `TouchSensorMapper`，将 1440 像素画布归一化；两个 C 多边形合并为一个逻辑 C。转换检查接触圆与全部区域的交集，不按最近中心点分配。圆心部分超出画布时，仍可覆盖边缘区域；`isDown:false` 明确表示离屏并移除该来源的全部覆盖。

外键接触是独立近似：每键占 45°，使用内半径 1.04、外半径 1.20 的环形扇区。它不模拟实物键行程，不代表毫米尺寸。传感多边形、音符显示中心和画面判定圈分别定义；可视化只把它们按归一化坐标叠加，不宣称硬件标定一致。来源及差异见[研究记录](../research/upstream-gameplay.md)。

## 手部轨迹格式

`hands` 的定义见 `src/MaiPlay.Core/Input/HandReplay.cs`。示例用一个圆近似左手掌面，在第 1～2 秒同时覆盖 A7、A8、D8、E8。

```json
{
  "ruleVersion": "majdata-dc19722-240-v1",
  "hands": [{
    "hand": "Left",
    "frames": [
      {"time": 0, "position": {"x": -0.601019, "y": -0.601019}, "contacts": []},
      {"time": 1, "position": {"x": -0.601019, "y": -0.601019}, "contacts": [
        {"id": "palm", "channel": "Touch", "offset": {"x": 0, "y": 0}, "radius": 0.18}
      ]},
      {"time": 2, "position": {"x": -0.601019, "y": -0.601019}, "contacts": []}
    ]
  }]
}
```

- `hand` 为 `Left` 或 `Right`，每只手至多一条轨迹。位置与接触日志使用同一归一化坐标。
- 帧时间严格递增。`position` 是手位标记的锚点，帧间线性移动；算法需自行提供绕行轨迹，显示层不会添加避障曲线。
- 每帧 `contacts` 是该时刻完整的接触部位集合，空数组表示离屏。`offset` 相对手位，圆心为 `position + offset`。同一只手可有四个指腹、掌面或指拇等多个部位，分别指定 Button / Touch。
- 接触部位可带 `delaySeconds`，默认为 0。同一只手的同名部位使用一致的有限非负延迟。轨迹照原时间显示，区域按下和释放事件都加上该延迟，再按时间稳定排序。掐键时，`pinch-thumb` 表示触屏的拇指。翻腕时 `outer-thumb` 按外键，延迟随触屏的 `inside-finger1` 至 `inside-finger4` 记录。
- 接触部位可带 `rigidGroup`。相邻帧中同组、同通道的部位按共同朝向插值，保持固定手形旋转时的间距，避免四指在半圈转向中缩到手位中心。未指定的旧日志继续使用线性偏移插值；显示与实际输入使用同一插值结果。
- 手部帧的可选字段 `buttonGlide` 为 `true` 时，指腹贴着外圈滑过，到下一帧之前不产生外键按压。触屏输入不受影响。旧日志省略该字段时保持原来的接触规则。
- 部位 `id` 在一帧内唯一。相邻帧中同 id、同通道的部位连续插值偏移和半径；新增或移除的部位在新帧时间生效。最后一帧必须释放全部接触。
- 轨迹在 240 Hz 网格和全部原始关键帧时刻转换为接触事件，再经过原有区域映射与判定器。保留关键帧可避免丢失短于一个采样间隔的按下／释放。显示位置可平滑插值，区域底色始终以判定器的 ON 状态为准。

输入文件大小限制仍由 `InputLog.Load` 持有；展开采样数量由 `HandReplay.MaximumSamples` 限制，避免极长的稀疏轨迹使导入无界展开。手部显示和接触模型没有毫米、腕部姿态或人体碰撞标定，不将回放通过等同于真人可执行。

## 示例生成

以下命令会写入示例谱面、配乐和日志，请使用单独的输出目录。它还会在同级目录生成 `HandTechniques`。

```powershell
dotnet run --project tests/MaiPlay.GameplayHarness -c Release -- --hand-samples artifacts/samples/HandReplay
```

核验结果写入 `artifacts/human-planner-validation/sample-results.json`。可在命令末尾附加本机歌曲目录，生成该曲 Expert 的 `official-expert-hands.json` 和对应的 `.results.json`。

## 离线验证结果

```powershell
dotnet run --project tests/MaiPlay.GameplayHarness -- samples/Gameplay/maidata.txt samples/Gameplay/inputs.json artifacts/gameplay-validation/sample-results.json
```

省略输入文件时，程序按全程无操作处理。Harness 对谱面内每个难度输出最终成绩、全部过程/判定事件和 Slide 区推进轨迹。结果的 `TimingKind` 区分头判、长音符头判、组继承和 Slide 尾判。长音符最终偏差沿用头判记录；`Reason=head-timeout` 时的 0.15 / 0.3 秒是上游的头判超时标记，不是实测输入偏差。组继承复用成功成员的偏差。Slide 超时无一次可测的尾输入时，偏差为 null，保留失败原因和剩余区数。

达成率沿用[现有契约](specs/achievement.md)。Critical Perfect、Perfect、Great 分别计 3、2、1 分，Good 和 Miss 不加 DX 分。命中后 Combo 加一，Miss 或 TooFast 时清零。Fast/Late 沿用上游规则。Critical Perfect 不显示快慢，其他成功判定按偏差方向统计，零偏差降级和超时 Good 归 Late。每个音符只结算一次。
