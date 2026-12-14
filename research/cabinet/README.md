# 双人机台模型

在本目录运行 `npm ci`、`npm run build`，用支持 WebGL 2 的浏览器打开 `dist/MaiPlay.html`。预览页可以离线运行。左键旋转，右键平移，滚轮缩放。按住任意键帽或用数字键 1–8 操作右台。切到「键帽」可慢放右台 1 号键。

「导出 GLB」将当前行程写入 16 条独立的旋转动画。节点及对应动画名为 `P1_K1` 至 `P2_K8`，从右上方开始顺时针编号。圆屏和副屏分别为 `P1_Screen`、`P1_SubScreen` 及对应的 P2 节点。预览页的灯色反馈由脚本控制。GLB 提供静态待机贴图与键帽运动轨道。播放器独立更新屏幕和按键。

## 尺寸与依据

- [日版手册](https://static.manalogues.com/files/MaimaiDX.pdf#page=22)第 1–3 页给出安装后的宽、深、高 2021 × 1342 × 2199 mm，深度包含地垫。外壳截面、圆屏中心高度约 1273 mm、面板后倾约 19° 按图估算。
- [按键拆解图](https://static.manalogues.com/files/MaimaiDX.pdf#page=119)和 [MMT-2000 部件图](https://static.manalogues.com/files/MaimaiDX.pdf#page=173)用于区分键框、活动键帽和键轴。轴位、外缘行程和阻尼为动画估值。默认行程 6 mm，2–8 mm 的预览范围保留了键帽与底板之间的间隙。
- [世嘉实机照片](https://segaarcade.com/games/maimai-dx-twin)与[日版正面图](https://maimai.sega.jp/maimai_finale/news/2019-07-01-2/190701_img1.png)用于核对外形及配色。右侧圆屏使用 [idle-2p.png](idle-2p.png)，取景中心由 `controls.js` 中的 `centerY` 指定。右侧副屏使用与圆屏图片背景一致的纯白底（`#fdffff`）。其余待机画面、标识和地垫图案由 MaiPlay 绘制。

建模坐标采用毫米，Y 轴向上，正 Z 朝玩家。根节点缩放为 0.001，导出单位为米。该模型仅用于展示，不改变手位求解、传感坐标和判定。

播放器的模型资源为 `src/MaiPlay/Assets/Models/Cabinet.glb`。更新模型时在默认行程下导出并替换此文件。播放器按节点名称绑定左侧两块屏幕、八组活动键帽及各自的转轴，使用输入时间线驱动键帽。
