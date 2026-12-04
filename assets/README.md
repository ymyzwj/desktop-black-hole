# 美术资源

缺图也能启动，窗口会退回矢量占位。有素材时由透镜加载，不要改安全删除代码。

| 路径 | 用途 |
| --- | --- |
| `assets/black-hole/event-horizon.png` | 事件视界静帧 |
| `assets/accretion-disk/disk.png` | 吸积盘静帧。没有循环帧时用它 |
| `assets/accretion-disk/loop/` | 循环动画帧（`*.png` 或 `*.webp`，按文件名排序）。可选 `loop.fps`，默认 30 |
| `assets/accretion-disk/disk.webm` | 循环动画原片。运行时先用静帧或已抽出的 `loop/` 帧，不直接解码 |
| `assets/warp-reference/` | 弯曲效果参考图，只给对照，运行时不加载 |

`event-horizon.png`、`disk.png` 和循环帧都是 `#00FF00` 绿幕原图，运行时已经抠像。圆形主体。不要把系统图标或整张桌面截图放进运行时加载目录。
