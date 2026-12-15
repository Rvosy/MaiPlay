# 音频与音效

MaiPlay 使用 NAudio 2.2.1 访问 Windows WASAPI 共享模式，音乐和判定音效共用一条立体声输出。OGG 使用 NAudio.Vorbis 1.5.0 解码，WAV、MP3 等使用 AudioFileReader。支持单声道和双声道，解码或设备错误会显示在界面中。设计依据见 [ADR-0003](adr/0003-replay-audio.md)。

调整音量、排查无声和音画偏移见[播放器常见问题](guide/player.md#常见问题)。

## 播放时钟

音乐由独立线程解码、变速并重采样至 48 kHz，最多预读十块各 100 ms 的双声道浮点数据。输出线程注册 MMCSS Audio，按 WASAPI 事件补充共享缓冲，请求 100 ms 容量。系统负责适配端点格式。设备时钟以已提交帧数减去当前排队帧数计算，预读和排队数据不提前推进谱面。

开播前用同一套判定逻辑生成音效时间表，随后重置回放状态。混音器根据当前起点、实际倍率和事件时间定位输出帧。即使两次界面更新之间有多次击打，也按各自的采样位置发声。音乐与音效分别调节音量，相加后由 `StereoPeakLimiter` 对左右声道施加同一增益，峰值限制在 0.98，恢复时间常数为 50 ms。设置页试听和跟随结算动画的笑声单独播放。

`Load(path, minimumDuration, leadIn)` 在音乐前补入预卷静音，起点为 `-leadIn`，并在曲末补静音至 `minimumDuration`，让判定完成。暂停停止设备消费并保留缓冲。跳转、重开和切速先停止旧输出并等待工作线程退出，再重新定位和建立时钟。跳过的击打声不会补播，活动中的 TouchHold 会恢复。变速范围为 0.25～2 倍，音乐音高随速度改变，音效保持原速。

画面按窗口动画帧读取播放时钟。播放中在相邻帧间按实际倍率推进，限制在设备已播放位置之前的一个共享缓冲更新周期内，消除阶梯式读数造成的抖动。录屏中画面比音乐晚时，在「设置 → 声音」输入正的画面偏移，画面早时输入负值。偏移按实际毫秒换算到对应倍率的谱面时间，默认 0。暂停、定位和逐帧以原始音乐时间为准。偏移只能补偿固定时差。

MP3 的界面时长采用 Windows 解码器报告的 PCM 长度，可能包含一个编码帧的填充。[早期验收](VALIDATION.md)用的四首 MP3 与 ffprobe 容器时长均相差 24 ms；这不是 UI 累积漂移。此版没有提供硬件/编码延迟校准，不宣称与机台经过校准的延迟完全相同。

## 默认音效

启动时从[程序资源目录](guide/development.md#默认资源)加载 SDEZ166 默认音效，普通 Tap 的 Critical Perfect 和 Perfect 共用判定音，Great 和 Good 各有独立判定音，音乐和音效保持独立音量。文件名沿用上游名称，支持单声道、双声道 WAV，单个文件不超过 60 秒。缺失的音效静音，目录不可用或解码失败时报告错误并继续播放音乐。程序不生成替代音效。

## 外键打击声

「启用音效」同时控制判定音效和外键打击声，两者的音量可分别调节。算法游玩与输入回放按实际外键按下时间发声，空按也响。同一键有多个输入来源时，只在从松开变为按下时响一次。触屏、松键和 Hold 尾判不触发外键声。Auto Play 按 Tap（含星头）和 Hold 头模拟按键。

开场空打沿用所选片段的外键按下和释放时刻，按键声与键帽动作一起提前。音乐零点前也能听到拍键和扫键声。空打没有判定音，关闭「启用音效」或将「外键打击声」调到零即可静音。

ALL PERFECT 出现后的三次双押使用外键打击声音量，按结算演出的时间一起编排。即使音乐已经结束，仍能听到三拍。中断结算演出时，未播放的拍键声也随之取消。

外键声由程序合成，独立于判定音效包。普通拍键和扫键各有 12 种轻重与共振略有差异的音色，每次回放按相同顺序轮换。扫键起手保留拍击声，同一只手贴着键缝滑入下一键时，改用较轻的触底声和短摩擦声。Auto Play 和缺少滑行标记的日志沿用普通拍键声。同刻按下多个键时，每键音量除以同时按下的键数的平方根。

## 事件语义

普通星头命中时按 Tap 的判定档位和音量播放，走内屏也一样。多条滑轨共用一个星头时只响一次，无头滑轨不补打击声。同一时刻多个音符共用同一个采样时只播放一次。

| 声音设置 | 控制范围 |
| --- | --- |
| Note | 普通 Tap 和星头、Hold、EX、Touch、TouchHold。失误与结算笑声也沿用这一档音量。 |
| 绝赞 | Break 击打，包括绝赞星头和绝赞 Hold 头。 |
| 星星 | 全部 Slide 和 Wifi 起滑时的普通滑轨声。 |
| 绝赞滑轨 | Break Slide 和 Break Wifi 起滑时的附加音，以及 Critical Perfect 完成音。 |

星头与滑轨分别读取各自的 Break 标记。起滑时的两层声音按 SDEZ166 的 `GameSingleCueCtrl` 分开混入，[SEGA 的音量选项说明](https://info-maimai.sega.jp/3737/)也列出了独立的绝赞滑轨音量。内置音效在导出时合并过起滑声，并从完成音中扣除了欢呼声。加载时按导出增益还原这两项，让普通滑轨声只混入一次，让完成音完全由「绝赞滑轨」控制。

参考 MajdataPlay `dev` 提交 `dc19722d602f099131d93b37091624ad30150ad1` 的 `NoteAudioManager.cs` 及 `TapDrop.cs`、`HoldDrop.cs`、`TouchDrop.cs`、`TouchHoldDrop.cs`、`SlideBase.cs`、`WifiDrop.cs` 调用链。分档与触发分支已按 GPL-3.0 适配，源文件保留固定版本归属。

| 事件 | 声音 |
| --- | --- |
| 普通 Tap / 星头 | Perfect 各档 `tap_perfect.wav`，Great 各档 `tap_great.wav`，Good `tap_good.wav` |
| EX Tap / Hold 头 | `tap_ex.wav` |
| Break Tap / 星头 / Hold 头 | `break_tap.wav`，仅 Critical Perfect 叠加 `break.wav`（Break 优先于 EX） |
| Hold 头 / 尾 | 头按上述标记；尾按最终等级的普通 Tap 声音，不重放 Break/EX 头音 |
| 普通 Touch | `touch.wav`；Break Touch 按 Break Tap |
| TouchHold 头 / 持续 / 尾 | 真实头判只启动 riser；尾按最终等级的普通 Tap 声音。理想 Auto Play 保留上游头部 Tap 声音 |
| Firework Touch / TouchHold 的成功判定 | 额外 `touch_hanabi.wav`；真实 TouchHold 在尾判触发；理想 Auto Play 按上游调用在头尾触发 |
| Slide / Wifi 实际首次推进（Auto 为开始移动） | `slide.wav`，Break 轨迹叠加 `slide_break_start.wav` 的独立附加音 |
| Break Slide / Wifi 完成 | 仅 Critical Perfect 播放还原后的 `slide_break_slide.wav` |
| 普通 Slide / Wifi 完成 | 没有额外音效 |
| Great / Good / Miss | 判定时播放 1.5 秒短笑声。Great 和 Good 保留原击打声，Miss 不播放击打声 |

短笑声从结算音频 `Assets/Laugh.ogg` 的开头截取，按 Note 音量的 50% 播放，带短淡入和淡出。所有 Perfect 档均不触发。连续失误时等上一段播放结束后才接受新的触发，跳转不补播。曲尾有失误时，播放时长会预留足够的静音尾段，保证 2× 播放也能听完。关闭音效会一并静音，整曲 ALL PERFECT 的结算演出仍使用原始完整音频。

`tap_miss.wav` 在当前上游用于 Mine 失败，并非普通 Miss 提示音；本版不支持 Mine，因此不会播放它。`answer.wav`、`answer_clock.wav`、`answer_mine.wav` 是独立的谱面引导/计时声，不代表命中；本版没有开启此类额外声音。`break_slide.wav` 不是当前 `NoteAudioManager` 的 Break Slide 完成声音，不能按名字猜映射。

算法模式由实际判定触发分档音效；无输入不发成功音。TouchHold 释放和恢复分别停止与恢复持续声，头未命中但体区有效按住也按实际体状态反馈。TouchHold 持续声会在完成、重开时停止，暂停时冻结、继续时恢复，多个同时进行的 TouchHold 共用一条持续声。riser 单次播放，按活动区间截断。

## 验证

常规测试不要求连接声卡。可另外运行真实 Windows 音频设备 smoke，音量为零：

```powershell
dotnet run --project tests/MaiPlay.AudioSmoke
dotnet run --project tests/MaiPlay.AudioSmoke -- "D:\Songs\example\track.mp3" "D:\Songs\example\track.ogg" --sfx "D:\MajdataPlay\Assets\StreamingAssets\SFX"
```

它检查预卷与静音尾、无 UI 更新时的设备时钟、暂停恢复、快速重开、跳转、变速、TouchHold 和密集音效。单元测试直接核对混音后的采样值及触发位置。静音设备检查不能验证扬声器听感或录屏端到端偏移。
