# 手顺求解原理

MaiPlay 根据音符的位置和时间安排双手动作，再把动作转换成按键和触屏输入，逐个音符检查判定。

[内置示例](guide/player.md#慢星预处理与换手)的第 6～9 秒有一颗慢星。谱面中的 `8-3[0.3##2.4]` 表示打完 8 号星头后等待 0.3 秒，再用 2.4 秒滑到 3 号键。第 7、8 秒还要各打一次 8 号键。求解器把星头、划星和两次复打分开安排，左手就可以做完预处理再回到 8 号键，右手负责接尾。判定器会检查左手离屏时还剩哪些触区，以及右手能否按时划完。

## 求解流程

1. 把音符拆成带有时间和位置要求的动作，识别双押、纵连、转圈、长按和星星等配置。
2. 用束搜索比较点按、连扫、换手等打法。每段结束时保留一组候选，记录双手的位置和各自的空闲时间。下一段从这些状态继续搜索，还在长按或划动的手会限制下一段的分工。
3. 将手指和掌面的接触转换为按键和触区事件。判定器以 240 Hz 回放整首歌，沿途误触的音符也会参与判定。
4. 根据误触和漏判的位置，调整落手时机、接触范围或局部分工。替换原有动作后，重新检查整首歌的判定、移动速度和双手碰撞。
5. 在保持判定结果的前提下调整扫尾、起手和离屏后的回手动作。渲染器根据最终轨迹生成角色姿势。

各类动作的适用条件见[常见打法](TECHNIQUES.md)。命令行示例见[手顺导出与复查](guide/development.md#手顺导出与复查)。

## 求解报告

`criticalPerfectCount` 和 `perfectCount` 分别统计全曲的 Critical Perfect 和 Perfect。成绩和动作可行性分开记录。

| `results.json` 字段 | 取值为 `true` 的条件 |
| --- | --- |
| `isAp` | 全曲只有 Critical Perfect 和 Perfect |
| `isApPlus` | AP 且所有 Break 都判为 Critical Perfect |
| `isDxScoreMax` | 所有音符都判为 Critical Perfect，DX 分达到理论值 |
| `isExecutable` | 没有动作缺口，判定数完整，运动诊断通过速度和手部圆碰撞检查。允许出现 Perfect、Great、Good 或 Miss |
| `isSolved` | `isDxScoreMax` 和 `isExecutable` 均为 `true` |

`gaps` 只记录未分配独立动作且未获得 Critical Perfect 的音符。已有动作顺带击中或通过 Touch 组判继承获得 Critical Perfect 的音符不计入缺口。已分配动作也可能打早或打晚，因此没拿到 Critical Perfect 的音符数可能多于缺口数。

搜索会舍弃部分候选，未找到解的谱面仍可能有可行打法。即使 `isSolved` 为真，也只能说明这套手顺通过了当前模型的检查，无法保证真人能完成。

## 实现分工

| 层 | 入口 | 职责 |
|---|---|---|
| 谱面需求 | [`GameplayDemandCompiler`](../src/MaiPlay.Core/GameplayDemand.cs) | 保留音符、通道、目标区域和谱面要求的时间；星头与滑动轨道分别进入规划 |
| 配置识别 | [`PatternAnalyzer`](../src/MaiPlay.Core/PatternAnalyzer.cs) | 将需求切为单击、双押、双押流、纵连、交互、轴、楼梯、转圈、散点、长按、Slide、Wifi 和 Touch 等段落 |
| 独立 Slide 连接 | [`SlideConnections`](../src/MaiPlay.Core/SlideConnections.cs) | 识别名义时刻及端点一致的独立轨道，测量连续接缝与接力结果 |
| 打法候选 | [`TechniqueCandidates`](../src/MaiPlay.Core/TechniqueCandidates.cs) | 为当前段提供同手、交互、单手扫键、左右接力、双手并扫等适用候选，并保留自由分手候选 |
| 轨迹与接触 | [`ContactTrajectoryCompiler`](../src/MaiPlay.Core/ContactTrajectoryCompiler.cs) | 掌面与四指接触、触区中心、Slide 校准和 Wifi 双手轨迹 |
| 搜索与运动约束 | [`HumanPlanner`](../src/MaiPlay.Core/HumanPlanner.cs)、[`HumanMotionModel`](../src/MaiPlay.Core/HumanMotionModel.cs) | 连接各段动作，检查占手、速度及手部圆碰撞，计算移动、偏侧、投影交叉及时机调整成本 |
| 既有接触覆盖 | [`DemandCoverageProbe`](../src/MaiPlay.Core/DemandCoverageProbe.cs) | 用单音符真实回放确认已有接触能否直接打到 Tap、Touch 或 Slide，为搜索排序提供依据 |
| 整曲核验 | [`HandReplay`](../src/MaiPlay.Core/HandReplay.cs)、[`PlaybackSession`](../src/MaiPlay.Core/PlaybackSession.cs) | 把轨迹转换为真实输入，再确定判定、成绩及失败位置 |

## 候选排序与剪枝

每段候选都从上一段保留下来的搜索状态继续。长按和滑动占用的手会约束后续段落，星头与轨道允许分手；不会在配置边界重置双手。打法偏好按段内动作数量累计，避免长段的自由分手只承担一次很小的偏好成本。配置名称用于产生候选和统计，不直接决定某段必须使用哪一种打法。识别结果目前是互斥分段，不能当作社区配置叫法的完整分类，也不能据此宣称已经归纳每个等级的全部特点。

配置通常按接触模板的开始时刻排序，谱面需求保留原来的逻辑时间。Wifi 的提前接触属于可选打法，因此按谱面起滑时刻排入搜索，避免提前占用双手、截断此前的扫键。动作候选可以延后入屏并保留原末区时刻，按实际缩短的移动时间检查速度，再以完整回放核验。首个接触仍可提前，但须与此前已分配动作相容。

Wifi 初始搜索使用双手并拢的横掌动作。每手由三个重叠接触圆近似整掌，按当前比例约长 178.8 mm、宽 89.4 mm。两手内端相接，保持间距和朝向，沿 Wifi 方向同步直线滑动。尺寸由 `ContactTrajectoryCompiler.PalmRadius`、`WifiPalmHalfAxis` 和 `PalmHalfLength` 持有，尚未实机标定。规划器将双手作为完整动作分配，共用起止时机。分手确定后再检查三个末区。长轨可以先到圆心再加速，短轨尽量利用完整的滑动时间。同起点的弧线可能被提前带走，此时尝试指尖入屏，经过圆心再展掌。延伸时核验速度上限、碰撞和整谱判定。

判定器仍独立推进 Wifi 的三条区域队列，三路都完成才结算。默认同步横掌不改变这个规则。只有实际误触反馈选中小手时，才核验窄接触分路划动的备选；这种分路动作不作为默认双掌打法。

同刻 Touch 与 TouchHold 会尝试先完成短 Touch、再进入持续按压，也会比较按触区位置从左到右、从右到左以及依次访问相邻触区的顺序。Touch 的击打时机由 `HumanPlanner.Shifts` 提供，允许在窗口内连续完成多个接触；是否能够共用一只手仍由占手和移动约束决定。

搜索每步先按未分配接触动作数，再按成本和适用的后继输入预估排序；双手 Wifi 对应两个基础接触动作。剪枝在最低未分配动作数的状态中，先保留不同左右手布局的代表方案，再保留各布局下左右手分别最早释放的方案，最后补满搜索宽度。布局还区分完整 Slide 尾部，给持续划动和较早腾手的方案保留空间；各类候选共享同一个宽度限制。状态包含双手当前动作、Wifi 分支和接近动作的起始时位；另一只手的位置按当前候选时刻插值。对同方向连续扫键，接近轨迹沿外圈持续接触，替换逐键抬手，并按弧长检查移动速度和计算成本。

`HumanPlannerOptions` 默认搜索宽度为 64，整曲核验候选数为 4。候选经过真实回放后，依次比较手部圆碰撞数、超速分段数、没拿到 Critical Perfect 的音符数、达成率、缺口数和搜索成本。满足运动约束的手顺优先，即使另一套手顺能拿到 DX 分理论值。搜索会剪枝，状态也没有保存完整判定器历史，结果不保证全局最优或找到所有可行手顺。

## 搜索范围与局部重排

[搜索入口](../src/MaiPlay.Core/HumanPlanner.Repair.cs)在音符数超过搜索宽度且宽度大于 12 时先用 12 个状态、每轮一个整曲核验候选试算。短谱和显式设置的小宽度直接按传入参数求解。[剪枝](../src/MaiPlay.Core/HumanPlanner.Pruning.cs)先为缺口最少的候选计算前瞻，保留不同手位和各手最早释放的时机。还有名额时才计算其余候选。

初解仍有失误时，将谱面时段、实际动作、扫键前驱和接触覆盖关系合并，只在两手均能赶到下一落点的空档切分。相邻失误合并处理。局部搜索使用完整宽度，拼回原音符编号和双手轨迹后，重新核验整首的速度、手距和逐音判定。接缝无法通过时向两端扩展。局部重搜累计达到一首的音符量时转入完整整曲搜索，保留初解和已通过核验的改进参与比较。

同一套动作和搜索模式下，如果只改了时移或禁扫提示，搜索会保留上一轮各配置结束时的候选及顺序，从第一处提示变化的配置重新展开。更换动作、接触方案或搜索模式时从头计算。核验多个候选时，共用的关键帧可复用输入事件，判定仍从头回放整谱。

## 一笔画与换手

`SlideConnections.Analyze` 检查两颗独立的星星能不能一笔画。前一颗的尾键和后一颗的起键要相同，结束和起划要在同一时刻，路径端点也得重合。前后各只有一种接法时，搜索才会把它们连起来。Wi-Fi、分岔和汇合仍然自由分手。同一颗星星里的多段路径不参与这一步。

链上的每条 Slide 同时保留经过判定校准的短尾候选和完整名义轨道候选。完整轨道可在接缝继续由原手划动，编译时直接续上接触；另一手接管也从初次搜索参与比较。换手承担有限操作成本，同手重新落手也有断触成本，后续接键收益可以抵消交接成本。星头继续单独分配，不随划手机械交换。

完整轨道允许整体时移。前轨被判定反馈提前或延后后，后轨还会从前轨实际结束时刻推导同一时移，避免反馈修复把连续链拆开。连接识别始终使用谱面名义时刻，续触则检查实际出口与后轨入口的时间和位置。

剪枝时，`HumanPlanner.TailLookahead` 预估链尾之后前两组非 Slide 输入的进入动作。双输入组比较两种左右分配，单输入组比较两只手的到达代价；预估只影响保留顺序，不累计进最终动作成本。它没有完整求解这两组输入，也没有在预估中模拟整条链的所有未来换手。后续需求实际进入搜索后，仍按真实占手、接触、速度和判定计算。链上持续动作降低偏侧与投影交叉的软罚分，物理碰撞检查保持有效。

接力需要有实际释放和进场时间，不能只替换责任手标签。搜索检查新轨迹与另一手已有接触的连续距离；被后续扫键替换的旧尾部按实际覆盖时刻截断。若没有无碰撞的候选，可以保留缺口。当前仍使用已有接近路径和时移候选，尚未为所有交接自动生成抬高、退让或绕行路线。

`HumanPlanDiagnostics.SlideConnections` 记录每个名义接缝的前后责任手、断触时长、实际端点距离和速度变化。`Continuous` 表示同手且接缝没有测得离屏时段，`IsRelay` 单独标识接力。没有独立划轨动作时，责任手记录为空；轨道可能被已有动作覆盖，需要结合 `CoveredDemands` 和实际判定，不能把空记录直接算成漏解。接力次数不能独立决定优劣；链尾接键是否顺畅仍需结合双手轨迹与后续任务判断。

## 速度与反馈

速度检查覆盖空中移动、滑动内部各段和连续扫键。搜索与最终轨迹使用同一段移动时间。扫键与普通按钮共用 `HumanPlanner.Shifts` 的微小时移候选，让密集双押扫在原有的 Critical Perfect 判定窗口内衔接，仍检查实际弧长和速度。同手、同向的相邻扫键可以跨配置段继续，单扫转双扫不再强制抬手；跨段连接仍须符合邻键、时间和速度约束。连续扫键以四指刚进入目标键的边缘作为到达点，只有新落手才检查邻键误触并选择更靠内的安全落点。短非 Wifi Slide 若原轨迹超速，可以在 `HumanPlanner.PrepareMotion` 规定的时机搜索范围内延长划动，再接受整曲核验；仍须实际经过判定区。

普通纵连优先让一只手守住同一键。前后两个单手偏好间隔内还有别的键，且拍距大于偏好间隔的三分之二（默认约 83.33 ms）时，`HandContinuity` 标记同列相邻击打。此时将 `HumanMotionModel.RepetitionCost` 的成本移到换手一侧，优先把另一手留给邻近动作。孤立纵连或更快的段落仍按同手连续击打的负荷比较交替方案。至少四连且前后双押都恰好在该键左右两侧时，两手只需各移一键，也可以交替。搜索取谱面与实际间隔中较短的一项，避免判定窗口内的微小时机调整把快连打算成慢连打。交互和轴段内，换键后的独立落手同样计入负荷。跨段只对连续单键 A–B–A 中相隔不超过单手偏好间隔一半的换键使用同样的负荷曲线。另一手被长按或滑动占用时仍可选单手打法。

Hold 和 TouchHold 通过 `HumanPlanner.MotionVariants` 同时保留原尾部与提前释放候选。提前释放可以为紧接的大位移或密集 Touch 腾出移动时间；能否保持 Critical Perfect 由整曲回放中的实际持续按压比例决定。同一搜索状态能为长按找到可行分配时，不再主动跳过它来为后续短音符腾手；无法分配时仍保留明确缺口。

扫键可以接入单个 Hold，也可以从含 Hold 的双押起扫或在双押上收尾。首拍有一手长按时，另一手仍可从同拍短键连续扫三键。时长不超过一次点按接触的短条可沿弧接续，仍由 Hold 判定器按实际输入结算。较长的条从沿弧到达时开始按压，随后落到键心，释放入口相邻键。高速双扫有缺口时，除两列独立调整时机，还可从末拍按弧长和速度上限倒推各双押最晚可用的时移，优先沿用已有的判定反馈。

连续扫键会撞上另一手正在按住的位置时，可在前一 Tap 实际触发后释放，再离屏移到后一个键继续扫。落点适度收进目标键，避免虽跳过占用区却仍在邻键边缘相撞。该候选继续检查实际移动时间、速度和回放判定，不能绕过仍在按住的 Hold。离屏只表示没有接触输入，尚无高度轨迹，不能据此证明手臂或空中的两手不会相碰。

### 误触与漏判分析

若双手隔键扫动提前碰到另一手下一拍的目标，反馈按实际按钮输入源定位造成误触的沿弧接近段，再核验该动作改用抬手击打的方案。扫键后仍有外键缺口时，会在原时移范围内补充更细的候选，保留之前的完整方案一起比较；不会因为候选变多、搜索剪枝改变而直接替换旧结果。

扫键前后相邻的外键缺口都可以触发细化。该轮还保留在当前段中点换手一次的候选，让尾键跨过半圈分界后仍可由当前手扫完；原有按键位分手、同手扫动等方案继续参与比较。新增接力候选只用于失败后的恢复，不改变初次搜索。

计划中的外键击打因持续占键而头判超时时，反馈通过 `InputState.Sample` 重放该键的输入，检查实际击打前后的全区状态，再追踪阻挡来源所属的扫键段。多个手指或双手无缝续压仍属于持续 ON，不能仅靠某个接触部位的松开判断按键已释放。提前误触约束和加入占键修复的约束分别生成候选，并从同一个原始方案开始核验；新增约束不能阻止原有可行方案参与整曲比较。

整曲核验发现 Slide 提前结束，或触摸轨迹提前触发 Tap、Hold 时，[`PlannerTimingFeedback`](../src/MaiPlay.Core/PlannerTimingFeedback.cs) 从实际提前量计算接触延后提示。Hold 的反馈回到头判时刻归因，不使用尾部结算时刻。每条恢复路线最多进行两轮接触反馈，每轮分别核验恢复原始时机、提前离开干扰区和按提前量延后的候选，只有比较结果改善才保留调整。提前方案复用已有 Slide 时机范围，不扩大判定窗口。被反馈调整的接触动作只要存在可行分配就优先保留；全部候选都无法衔接时才允许留下该动作的缺口。反馈复用同一搜索、占手约束和判定流程，不修改判定窗口，也不直接改写成绩。

Slide 提前结束时，反馈按尾区完成前一采样的实际输入源寻找干扰动作，不假定一定是该 Slide 自己的轨迹。延后量由原判定器的 Critical Perfect 判定窗口计算，避免把前一条轨道整体拖到下一条的目标时刻。若 Touch 或 TouchHold 因另一掌面从早窗之前持续压住同一区、遮住计划输入的上升沿而头判超时，也会对这个实际阻挡动作尝试小手。TouchHold 可能在尾部结算为 Good，因此按头判超时原因归因，不只检查最终 Miss。

普通 Slide 的尾部提前触发后续 Tap/Hold 时，反馈还会从该 A 区实际释放时刻推导提前离区的候选，使接触在后续头判早窗前结束。候选仍限制在已有 Slide 时移范围内，并与延后方案共同核验，减少将错误转移到 Slide 自身的情况。

若 A 区 Touch 已分配动作却头判超时，反馈会核对同一采样的输入与外键头判：只有 Touch 上升沿确实被同区 Tap/Hold 消费、该采样没有 Button 上升沿时，才尝试将 Touch 提前到该外键早窗之前。外键即使因 EX 规则判为 Critical Perfect，也不能掩盖这类输入争用。调整保留原掌面与 Touch 时移范围，并经过整曲回放比较。

快搜只尝试一次缩掌反馈。完整搜索中，新增诊断可能改变下一轮看到的误触来源，局部成绩较好的中间方案也可能丢掉后续缩手的机会。`HumanPlanner` 因此从同一个初始方案保留两条完整恢复路线：诊断路线包含上述外键头判反馈和扫键按段接力；基础路线使用原有反馈与扫键候选。诊断路线达到 `IsSolved` 时直接返回，否则独立完成基础路线，再比较最终结果。运动约束先参与比较；同等运动可行性下，诊断结果还须整体更优、保留基础结果的全部 Critical Perfect，且没有新增 Miss/TooFast。两条路线复用接触模板，不共享已接受的缩手集合或时机调整，不递归增加分支。一笔画与换手始终参与初次搜索，不依赖这项失败恢复。该规则不保证搜索中间状态逐音符不退步，也不保证找到全局最优解。

当前状态无法为 Tap、Touch 或 Slide 分配独立动作时，搜索会检查双手已有的触摸轨迹。若 `DemandCoverageProbe` 的单音符回放确认可以打出 Critical Perfect，该需求不增加搜索缺口代价；例如 Wifi 经过外圈与中心时可以同时覆盖后继按钮、Touch 和同刻普通轨道。同刻 Wifi 先分配双掌，再核验普通分支的覆盖。`HumanPlanDiagnostics.CoveredDemands` 记录被覆盖需求及相关动作的需求 ID。同一个双手轨迹组合的输入在当前配置段内复用，局部检查保留原采样相位，不计 TouchGroup 继承，也不把结果写入最终成绩。

两条反馈路线仍未解决时，普通 Slide 可补充靠内或弯曲绕行候选，为外键长按或另一手滑动留出空间。`ContactTrajectoryCompiler` 先用单轨真实判定校准候选，再交回同一搜索和整曲回放；接触面积不随路径变大。这里只枚举有限路线，不能保证所有双滑和分岔都能找到无碰撞解。

## 运动模型的范围

[`CabinetGeometry.Approximate43Inch`](../src/MaiPlay.Core/CabinetGeometry.cs) 为现有归一化坐标提供估算的毫米尺度。`ChartPoint` 以判定圈半径为单位；源传感画布和外键近似尚未独立对齐到实物尺寸。该尺度没有经过机台测量，不能把屏幕圆孔、判定圈、传感边界和外键视为同一物理半径。

速度上限、偏好速度和单手偏好击打间隔由 `HumanMotionModel` 构造参数持有，都是可配置的搜索假设，尚未经过人体标定。默认速度上限由 `HumanMotionModel` 构造函数按每秒 30 个判定半径换算，统一用于所有移动。它提供搜索范围，不能视为一般玩家的能力标准。搜索成本混合了距离、速度、偏侧、交叉、重复击打、打法偏好和时机调整，只用于方案排序，不表示能量消耗或体力负荷。

`HumanMotionMetrics` 统计生成轨迹的左右手路程、峰值速度、超速分段数、投影交叉次数与时长、方向反转次数，以及单手一秒内的动作峰值。投影交叉只表示屏幕平面中左手位于右手右侧；方向反转指相邻非零移动方向的夹角超过直角。动作峰值使用半开的一秒窗口，同手同刻开始的共享动作只计一次。

`HumanMotionMetrics.Collisions` 另行检查物理手部圆：两手均有 Button 或 Touch 接触时，合并双方关键帧，并计算每段相对直线运动的最近距离及重叠起止时刻，不只抽查关键帧或逻辑采样点。手部圆半径由 `HumanMotionModel.HandBodyRadiusMillimeters` 持有，独立于判定接触面的半径和偏移；改用指尖不会缩小实体占用。恰好贴边不算重叠。报告记录碰撞区间、持续时间、最近距离与时刻；没有双手同时接触的区间时，最近距离和时刻为 `null`。

这项检查只近似手心周围的平面占用。任一手离屏后，其高度未知，重叠投影不作为硬碰撞。部分动作另用三维姿势检查干涉，仍无法覆盖完整腕姿、手指、前臂和疲劳限制。轨迹仍由线段连接，出段反向成本和接缝速度差是诊断与排序依据，没有为全部拐点建立有限加速度约束。

初始搜索用掌面圆近似 Touch、TouchHold 和 Slide，半径由 `ContactTrajectoryCompiler.PalmRadius` 持有，当前比例下直径约 89.4 mm。按钮继续使用原四指接触。掌面是固定估算，不会在搜索中不断放大。整曲回放确认提前误触后，`PlannerTimingFeedback.FingertipCandidates` 找出相关触摸动作，规划器尝试把这些动作改成四指小手，其余动作继续使用掌面。缩小后的 Slide 会按相同接触形状重新校准；误触修复按实际成绩择优，时机调整仍是另一条可选修复路径。收尾时，独立的普通 Touch 尝试改用四指点按，已移时的点按在手路允许时回到原拍。成组落掌、带判和连续扫动保留需要的接触面。普通星星按实际接触区间尝试[双指划动](../src/MaiPlay.Core/SlideFingers.cs)，包含移时起滑和双星各自的独立轨道。整曲回放时先还原掉判的轨道，再检查邻近输入。宽覆盖、共划和接力保留原手型。

2D 中的圆点显示手位，触区高亮显示判定器收到的输入。接触圆用于计算覆盖范围，手部圆用于检查碰撞，两者都不等同于渲染出来的三维手形。

## 验证入口

配置识别、实际输入回放和运动约束的回归用例分别位于 [`GameplayDemandTests`](../tests/MaiPlay.Tests/GameplayDemandTests.cs)、[`HumanPlannerTests`](../tests/MaiPlay.Tests/HumanPlannerTests.cs) 和 [`HumanMotionModelTests`](../tests/MaiPlay.Tests/HumanMotionModelTests.cs)。Touch 长按衔接与密集同刻输入另有 [`HumanTouchSchedulingTests`](../tests/MaiPlay.Tests/HumanTouchSchedulingTests.cs) 和 [`HumanTouchCoverageTests`](../tests/MaiPlay.Tests/HumanTouchCoverageTests.cs)。[`HumanSweepPlanningTests`](../tests/MaiPlay.Tests/HumanSweepPlanningTests.cs) 覆盖不同速度、方向和起键的转圈及单扫接双扫；[`HumanRepetitionPlanningTests`](../tests/MaiPlay.Tests/HumanRepetitionPlanningTests.cs) 覆盖快慢纵连和另一手被长按占用的情况。这些用例均通过独立回放核对实际输入。

[`HandCollisionTests`](../tests/MaiPlay.Tests/HandCollisionTests.cs) 覆盖关键帧之间的碰撞、不同步关键帧、离屏与贴边、被后续轨迹替换的尾部、Wifi，以及两颗都要拿到 Critical Perfect 且双手不能相撞的对向双星。[双轨测试](../tests/MaiPlay.Tests/PairedSlideTests.cs)、[替代接触测试](../tests/MaiPlay.Tests/AlternativeContactTests.cs)、[横扫测试](../tests/MaiPlay.Tests/FanSweepTests.cs)和[扫键干扰测试](../tests/MaiPlay.Tests/SweepInterferenceTests.cs)分别核对前后衔接、手部输入和真实回放。[`PlannerComparisonTests`](../tests/MaiPlay.Tests/PlannerComparisonTests.cs) 核验成绩不变时仍报告动作退步，并区分连续划动与接力的中性变化。旧报告未包含这些检查，其中 DX 分达到理论值的谱面在新模型下仍需检查动作是否可行。

扫尾交接、Slide 提前离区、Touch 与 EX 外键争用输入，分别由 [`SweepRelayTailTests`](../tests/MaiPlay.Tests/SweepRelayTailTests.cs)、[`SlideTailContactFeedbackTests`](../tests/MaiPlay.Tests/SlideTailContactFeedbackTests.cs) 和 [`TouchClickFeedbackTests`](../tests/MaiPlay.Tests/TouchClickFeedbackTests.cs) 覆盖不同方向、起键或采样相位。完整反馈路线的保留由 [`CompleteFeedbackRouteTests`](../tests/MaiPlay.Tests/CompleteFeedbackRouteTests.cs) 核验，不依赖本地曲库。

已保存的分级对照见[紫谱 11+](../reports/human-planner/master-11-plus/comparison.md)和[红谱 12+](../reports/human-planner/expert-12-plus/comparison.md)。每份报告列出自身的验证范围、改善和退步；批量复验命令见[批量评估](guide/development.md#批量评估)。

14、14+ 的完整扫描使用[等级扫描脚本](../research/human-planner/level-scan.md)，覆盖本地所有难度编号中的所选等级。原始基线见[扫描报告](../reports/human-planner/level-14-baseline/README.md)，修复结果见[逐音符对照](../reports/human-planner/level-14-comparison/README.md)，剩余单错谱见[调查顺序](../reports/human-planner/level-14-final/one-error-charts.md)。

高难谱的动作验证见[连扫、预划与锁手对照](../reports/technique-study/player-methods.md#连扫预划与锁手对照)、[对拍、如龙扫与 14+ 全量对照](../reports/technique-study/alternation.md)、[手元与星尾对照](../reports/technique-study/handlab.md)和[慢星与回正对照](../reports/technique-study/preparation.md)。

架构取舍见 [ADR-0002](adr/0002-pattern-human-planner.md)。[早期规划器的整库扫描](../research/human-planner/2026-10-08.md)仅代表该次实验。
