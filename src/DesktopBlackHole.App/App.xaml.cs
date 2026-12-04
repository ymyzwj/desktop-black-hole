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
        var catalog = new PhysicalFileCatalog();
        var session = new QuantumCleanupSession(
            layout,
            [
                new UserTempScanner(catalog, classifier),
                new BrowserAndAppCacheScanner(catalog, classifier),
                new DownloadsInstallerScanner(catalog, classifier),
                new LargeFileScanner(catalog, classifier),
            ],
            gateway,
            classifier);
        var assistant = new HttpLlmCleanupAssistant();
        var panel = new CleanupPanelModel(
            new WindowsDriveQuery(layout),
            session,
            new ScriptedCleanupNarrator(),
            sink,
            assistant);
        var suctionHost = new WpfSuctionPlaybackHost();
        var absorb = new AbsorbCoordinator(
            classifier,
            gateway,
            sink,
            layout,
            new SpiralSuctionAnimation(suctionHost),
            new WpfAbsorbConfirmation());

        var lens = new SceneGravitationalLens();
        var window = new OverlayWindow(
            BlackHoleGeometry.Default,
            lens,
            absorb,
            panel,
            assistant);
        window.BindPresentation(lens, suctionHost);
        window.Closed += (_, _) => lens.Dispose();
        MainWindow = window;
        window.Show();
    }
}
