using System.Diagnostics;
using System.Windows;
using DesktopBlackHole.Core.Absorb;
using DesktopBlackHole.Core.Assets;
using DesktopBlackHole.Core.Cleanup;
using DesktopBlackHole.Core.Lens;
using DesktopBlackHole.Core.Overlay;
using DesktopBlackHole.Core.Recycle;
using DesktopBlackHole.Core.Safety;
using DesktopBlackHole.Windows;

namespace DesktopBlackHole.App;

/// <summary>
/// 组合根。着色器、吸入动画和新增扫描器在这里换实现，不必改回收站网关。
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        if (AssetCatalog.Missing(AppContext.BaseDirectory).Count > 0)
        {
            Debug.WriteLine("美术资源尚未到位，使用占位黑洞。");
        }

        var layout = WindowsSystemLayoutFactory.Detect();
        var classifier = new PathSafetyClassifier();
        var gateway = new RecycleBinGateway(classifier);
        var sink = new ShellRecycleBin();
        var session = new QuantumCleanupSession(
            layout,
            [new UserTempScanner(new PhysicalFileCatalog(), classifier)],
            gateway,
            classifier);
        var panel = new CleanupPanelModel(
            new WindowsDriveQuery(layout),
            session,
            new ScriptedCleanupNarrator(),
            sink);
        var absorb = new AbsorbCoordinator(
            classifier,
            gateway,
            sink,
            layout,
            new ImmediateSuctionAnimation(),
            new WpfAbsorbConfirmation());

        var window = new OverlayWindow(
            BlackHoleGeometry.Default,
            new PlaceholderGravitationalLens(),
            absorb,
            panel);
        MainWindow = window;
        window.Show();
    }
}
