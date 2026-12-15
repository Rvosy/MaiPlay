<div align="center">

# MaiPlay

舞萌 DX 手顺模拟器

[下载 Windows 版](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip) · [B 站演示](https://www.bilibili.com/video/BV1t8UAzFEmJ/) · [使用指南](docs/guide/player.md) · [项目文档](docs/README.md)

</div>

MaiPlay 根据 Simai 谱面计算双手打法，在三维机台上演示整首歌的手顺。遇到看不清的连打或滑轨，可以慢放或逐帧回看，找准左右手的落点和换手时机。

[![《系ぎて》Re:Master 双视角回放，点击观看 B 站演示](docs/assets/tsunagite-dual.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

## 快速上手

1. [下载 Windows x64 便携包](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip)，完整解压后双击 `MaiPlay.exe`。
2. 首次启动会打开示例谱面。要换歌，拖入歌曲文件夹、`maidata.txt` 或单曲 ZIP，再选择难度。找不到音乐时，点「补选音乐」。
3. 点右下角的「计算手顺」，完成后按空格播放或暂停。

## 手顺回放

《系ぎて》白谱 2 分 04 秒处有一串高速纵连。左上角的小窗展示双手的起手位置。主画面里，四指按下外键的同时，拇指也落在了屏幕上。这种打法叫作「掐键」。

[![《系ぎて》Re:Master 高速纵连的掐键动作，点击观看完整回放](docs/assets/tsunagite-jack.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

把时间轴拖到这串纵连前一两秒，调到 0.5×，观察双手从上一拍移到外键的过程。切到 2D，按 ← 或 → 逐帧查看触区。蓝色代表左手，红色代表右手。

如果换一侧起手更顺，可以在右侧选择「左右镜像」，再点「计算手顺」。

时间轴上的红线标出未解或没拿到最高判定的音符。在「问题音符」里选中一项，播放器会跳到对应位置前一秒。

[滑轨换手示例](docs/guide/player.md#滑轨换手示例) · [播放快捷键](docs/guide/player.md#播放控制) · [常见问题](docs/guide/player.md#常见问题)

## 手顺算法

在内置示例里，一条慢滑轨从 8 号键滑向 3 号键，途中还要再打两次 8 号键。如果左手一路划到底，右手就得跨过去接这两下。回放中，左手提前划过前半段，随后回到 8 号键，右手接着划到 3 号键。

MaiPlay 用束搜索比较不同的打法。每算完一段，程序会保留几种分手方案，根据双手的位置、松手时间和移动速度，判断下一拍能否接上。随后，程序会模拟整首歌的按键和触屏操作，逐个检查音符的判定，再针对误触和漏判调整附近的动作。

手掌尺寸和移动速度都是估算值。即使回放打出了理论值，练习时也可以按自己的手幅和习惯调整。

[手顺求解原理](docs/HUMAN-PLANNER.md) · [常见打法](docs/TECHNIQUES.md)

## 致谢与许可

感谢 [MajdataPlay](https://github.com/TeamMajdata/MajdataPlay) 及其贡献者。演示视频使用的 [Light DX 皮肤](https://www.bilibili.com/video/BV1sK4y1q78u/) 由成瀬鹿嶼narase_KASI 制作。

MaiPlay 源码采用 [GPL-3.0](LICENSE)。皮肤、音效等素材的权利归各自权利人所有，详见[第三方声明](THIRD-PARTY-NOTICES.md)。
