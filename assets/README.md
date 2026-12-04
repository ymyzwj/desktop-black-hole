# 美术资源

运行不依赖这里的文件。窗口里的黑洞目前是矢量占位。把素材放进来之后，由透镜和动画模块加载，不要改安全删除代码。

| 路径 | 用途 |
| --- | --- |
| `assets/black-hole/event-horizon.png` | 事件视界透明 PNG |
| `assets/accretion-disk/disk.png` | 吸积盘静帧。动画可用同目录 `disk.webm` |
| `assets/warp-reference/` | 弯曲效果参考图，只给对照，运行时不加载 |

透明底、圆形主体。不要把系统图标或整张桌面截图放进运行时加载目录。

`event-horizon.png` 和 `disk.png` 已经带透明通道，绿色 `#00FF00` 在提交前已经抠掉。若边缘还留着残绿，着色器仍可按 `#00FF00` 处理。`assets/warp-reference/` 只作对照，运行时不加载。
