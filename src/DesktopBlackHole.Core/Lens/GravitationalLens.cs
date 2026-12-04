namespace DesktopBlackHole.Core.Lens;

/// <summary>透镜参数。具体弯曲公式由着色器模块决定，合成壳只负责每帧写入这些值。</summary>
public sealed class LensParameters
{
    public double CenterX { get; set; }

    public double CenterY { get; set; }

    public double EventHorizonRadius { get; set; }

    public double WarpRadius { get; set; }

    /// <summary>0 为无弯曲，1 为默认强度。</summary>
    public double Strength { get; set; } = 1;
}

public sealed class LensRenderContext
{
    public LensRenderContext(
        int viewportWidth,
        int viewportHeight,
        TimeSpan elapsed,
        object? graphicsDevice = null,
        bool allowBackgroundCapture = true)
    {
        ViewportWidth = viewportWidth;
        ViewportHeight = viewportHeight;
        Elapsed = elapsed;
        GraphicsDevice = graphicsDevice;
        AllowBackgroundCapture = allowBackgroundCapture;
    }

    public int ViewportWidth { get; }

    public int ViewportHeight { get; }

    public TimeSpan Elapsed { get; }

    /// <summary>留给 D3D 设备。占位实现不使用。</summary>
    public object? GraphicsDevice { get; }

    /// <summary>为 false 时这一帧不许藏窗截屏。鼠标按下时叠加层会关掉它。</summary>
    public bool AllowBackgroundCapture { get; }
}

/// <summary>
/// 壁纸与附近图标的引力透镜。接入时实现本接口，并把画面画进叠加窗口的 LensHost。
/// 不要在这里删除文件。
/// </summary>
public interface IGravitationalLens
{
    LensParameters Parameters { get; }

    void Render(LensRenderContext context);
}

/// <summary>占位透镜：什么都不画。黑洞圆盘由 WPF 椭圆绘制，直到着色器落地。</summary>
public sealed class PlaceholderGravitationalLens : IGravitationalLens
{
    public LensParameters Parameters { get; } = new();

    public void Render(LensRenderContext context)
    {
    }
}
