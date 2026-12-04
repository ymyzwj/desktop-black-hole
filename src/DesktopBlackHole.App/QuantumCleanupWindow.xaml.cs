using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopBlackHole.Core.Cleanup;

namespace DesktopBlackHole.App;

/// <summary>
/// 量子清理对话面板。代码后置只做绑定、按钮、拖动和关闭，清理决策在 Core 面板模型里。
/// </summary>
public partial class QuantumCleanupWindow : Window
{
    private readonly CleanupPanelModel _model;
    private bool _ready;

    public QuantumCleanupWindow(CleanupPanelModel model)
    {
        _model = model;
        InitializeComponent();
        DataContext = model;
        DriveBox.ItemsSource = model.Drives;
        DriveBox.SelectedItem = model.Drives.FirstOrDefault(drive =>
            string.Equals(drive.Root, model.SelectedDrive, StringComparison.OrdinalIgnoreCase));
        model.Messages.CollectionChanged += OnMessagesChanged;
    }

    protected override void OnClosed(EventArgs e)
    {
        _model.Messages.CollectionChanged -= OnMessagesChanged;
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 构造时选中的磁盘不算用户操作，不自动扫描；之后换盘才开始对话。
        _ready = true;
        ChatScroll.ScrollToEnd();
    }

    private async void OnDriveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || DriveBox.SelectedItem is not DriveChoice drive)
        {
            return;
        }

        var changed = !string.Equals(_model.SelectedDrive, drive.Root, StringComparison.OrdinalIgnoreCase);
        _model.SelectedDrive = drive.Root;
        if (changed)
        {
            await _model.ScanAsync();
        }
    }

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        await _model.ScanAsync();
    }

    private void OnChooseAll(object sender, RoutedEventArgs e)
    {
        _model.ChooseAllOrdinary();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _model.ClearChosen();
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        _model.CommitChosen();
    }

    private void OnBlackHoleTab(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void DragWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() => ChatScroll.ScrollToEnd()), DispatcherPriority.Background);
    }
}
