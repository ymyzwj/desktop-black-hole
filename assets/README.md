# 美术资源

缺图也能启动，窗口会退回矢量占位。有素材时由透镜加载，不要改安全删除代码。

| 路径 | 用途 |
| --- | --- |
| `assets/black-hole/event-horizon.png` | 事件视界静帧 |
| `assets/accretion-disk/disk.png` | 吸积盘静帧。视频解不开、也没有循环帧时用它 |
| `assets/accretion-disk/disk-loop.mp4` | 官方绿幕循环视频。运行时逐帧解码，不把整段预载进内存 |
| `assets/accretion-disk/loop/` | 没有 mp4 时的循环帧（`*.png` 或 `*.webp`，按文件名排序）。可选 `loop.fps`，默认 30 |
| `assets/accretion-disk/disk.webm` | 预留的原片路径。播放优先用 `disk-loop.mp4` |
| `assets/warp-reference/` | 弯曲效果参考图，只给对照，运行时不加载 |

`event-horizon.png` 和 `disk.png` 是 `#00FF00` 绿幕原图，运行时抠像。`disk-loop.mp4` 同样是绿幕（1080×1080，约 7.83 秒，24fps，H.264，无声），没有透明通道。播放时用同一套抠像和去绿溢，不预抠成透明图，也不把静帧当纸片旋转。这段不是无缝循环：镜头在缓慢推近，首帧和末帧对不上，硬切会跳。播放器在结尾约 0.4 秒把画面交叉溶解回开头，并按剪影高度抵消推近，避免接缝处盘面尺寸一胀一缩。事件视界保持不动，只有盘面物质在动。圆形主体。不要把系统图标或整张桌面截图放进运行时加载目录。
