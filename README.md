<div align="center">

# MaiPlay

让奶娃先打一遍，看看这段手顺怎么拆。

[**下载 Windows 版**](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip) · [▶ 在哔哩哔哩看《系ぎて》白谱理论值](https://www.bilibili.com/video/BV1t8UAzFEmJ/) · [上手指南](docs/guide/player.md) · [更多文档](docs/README.md)

</div>

MaiPlay 是一款在 Windows 上看舞萌 DX 手顺的工具。选好谱面，奶娃就能演示一套双手打法。你可以跟着第一人称看落点，也可以把卡住的几秒放慢，看看哪只手起扫、在哪一拍换手、另一只手怎么接下一颗键。

[![《系ぎて》Re:Master 双视角回放，主画面看双手落点，左上角看奶娃整套动作。点击观看 B 站视频](docs/assets/tsunagite-dual.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

## 开始使用

1. [下载 Windows 便携包](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip)，完整解压后双击 **MaiPlay.exe**。首次打开会载入示例谱面。
2. 想看自己的歌，就把歌曲文件夹、`maidata.txt` 或单曲 ZIP 拖进窗口，选好难度。找不到音乐时，点 **补选音乐**。
3. 点右下角的 **计算手顺**。算好后按 **空格** 播放，再按一次暂停。

## 卡住的几秒怎么练？

以《系ぎて》白谱 **2 分 04 秒** 这串纵连为例。先看左上角的小窗，留意双手什么时候抬到上方。再看大画面，注意手指按外键时，拇指落在屏幕的什么位置。

[![《系ぎて》白谱的高速纵连，双手在上方按键，拇指伸向内屏。点击观看 B 站视频](docs/assets/tsunagite-jack.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

- **看起手**　把时间轴拖到难点前一两秒，调到 **0.5×**。先跟一只手，看它从上一拍怎么过来。
- **看换手**　切到 **2D**，按 **← / →** 逐帧看。蓝色是左手，红色是右手，亮起来的区域就是碰到的位置。
- **试镜像**　如果起手不顺，选右侧的 **左右镜像**，重新计算，再看换另一侧起手是否更舒服。

奶娃给的是一种参考打法。时间轴上的红线会标出没解出或没拿到最高判定的地方，点右侧的「问题音符」就能跳回去看。即使全曲理论值，也可以按自己的手幅和习惯调整。

[跟着内置示例学一次换手](docs/guide/player.md#跟着示例看一次换手) · [常用操作](docs/guide/player.md#定位和慢放) · [常见问题](docs/guide/player.md#常见问题)

## 致谢与许可

感谢 [MajdataPlay](https://github.com/TeamMajdata/MajdataPlay) 及其贡献者。演示视频使用的 [Light DX 皮肤](https://www.bilibili.com/video/BV1sK4y1q78u/) 由成瀬鹿嶼narase_KASI 制作。

MaiPlay 源码采用 [GPL-3.0](LICENSE)。皮肤、音效等素材的权利归各自权利人所有，详见[第三方声明](THIRD-PARTY-NOTICES.md)。
