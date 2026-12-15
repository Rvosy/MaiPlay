<div align="center">

# MaiPlay

舞萌 DX 手顺模拟器

[下载 Windows 版](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip) · [白系理论值手元（B 站）](https://www.bilibili.com/video/BV1t8UAzFEmJ/) · [使用指南](docs/guide/player.md) · [项目文档](docs/README.md)

</div>

MaiPlay 根据 Simai 谱面生成 3D 手元，尽量还原上机手顺。打高速纵连和交互时，除了正攻，奶娃也会尝试掐键、狗刨、对拍等邪道。慢星中间夹了键，还能先做预处理，腾出手来接键。

第一人称看落点，第三人称看交叉和回手。两个视角可以同屏慢放，切到 2D 还能逐帧检查蹭键和蹭星的位置。

[![《系ぎて》Re:MASTER 双视角回放，点击观看白系理论值手元](docs/assets/tsunagite-dual.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

## 手顺算法

一段交互单独看，可能左起右起都能打。要是后面紧接一圈，起手就得看哪只手能顺势接扫。

MaiPlay 用束搜索给整首歌排手顺。算法在每段结束时保留几种打法，根据双手的移动速度、单手连打间隔以及扫键、划星后的惯性，判断下一拍能否接上。双星容易卡手时，还会尝试换手、错开起滑或提前收手。

回放时，判定器按双手实际按到的键和碰到的触区计分。多扫一颗键、提前蹭到星尾，都可能掉分。遇到失误，算法会尝试重排这一段，再回放整首谱核对判定。

[求解原理](docs/HUMAN-PLANNER.md) · [常见打法](docs/TECHNIQUES.md) · [真人手元对照](reports/technique-study/preparation.md)

## 打法演示

### 双星预处理

这组对向双星，右手一掌带过中段，两边各留一截。等拍子到了，左右手各补一边，刚好避开交叉。

![对向双星预处理，右手一掌带过中段，双手分侧补尾](docs/assets/double-slide.gif)

### 白系 17 纵

《系ぎて》Re:MASTER 2 分 04 秒，17 纵左起，双手交替掐八下。最后一颗左手单点，右手直接接内扫。

[![白系高速纵连掐键，点击观看完整手元](docs/assets/tsunagite-jack.png)](https://www.bilibili.com/video/BV1t8UAzFEmJ/)

## 快速上手

1. [下载 Windows x64 便携包](https://github.com/Rvosy/MaiPlay/releases/latest/download/MaiPlay-win-x64.zip)，完整解压后双击 `MaiPlay.exe`。
2. 拖入歌曲文件夹、`maidata.txt` 或单曲 ZIP，选择难度。首次启动也可以直接用内置谱面。
3. 点「计算手顺」，完成后按空格播放。↑ / ↓ 调整倍速，← / → 逐帧回看。

[播放控制](docs/guide/player.md#播放控制) · [判定与失误](docs/guide/player.md#判定与失误) · [常见问题](docs/guide/player.md#常见问题)

## 致谢与许可

感谢 [MajdataPlay](https://github.com/TeamMajdata/MajdataPlay) 及其贡献者。演示视频使用的 [Light DX 皮肤](https://www.bilibili.com/video/BV1sK4y1q78u/) 由成瀬鹿嶼narase_KASI 制作。

MaiPlay 源码采用 [GPL-3.0](LICENSE)。皮肤、音效等素材的权利归各自权利人所有，详见[第三方声明](THIRD-PARTY-NOTICES.md)。
