using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopBlackHole.Core.Cleanup;

namespace DesktopBlackHole.App;

/// <summary>
/// 量子清理对话面板。代码后置只做绑定、对话输入、文件定位、AI 配置抽屉和窗口控制；
/// 清理决策与安全护栏全部在 Core 模型与回收站网关里。
/// </summary>
public partial class QuantumCleanupWindow : Window
{
    private readonly CleanupPanelModel _model;
    private readonly HttpLlmCleanupAssistant? _assistant;
    private bool _ready;
    private bool _syncingDrive;

    public QuantumCleanupWindow(CleanupPanelModel model, HttpLlmCleanupAssistant? assistant = null)
    {
        _model = model;
        _assistant = assistant;
        InitializeComponent();
        DataContext = model;
        DriveBox.ItemsSource = model.Drives;
        SyncDriveSelectionFromModel();
        LoadAiConfigIntoDrawer();
        model.Messages.CollectionChanged += OnMessagesChanged;
        model.PropertyChanged += OnModelPropertyChanged;
    }

    protected override void OnClosed(EventArgs e)
    {
        _model.Messages.CollectionChanged -= OnMessagesChanged;
        _model.PropertyChanged -= OnModelPropertyChanged;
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
        if (!_ready || _syncingDrive || DriveBox.SelectedItem is not DriveChoice drive)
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

    private async void OnSendChat(object sender, RoutedEventArgs e)
    {
        await SendInputAsync();
    }

    private async void OnChatInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            await SendInputAsync();
        }
    }

    private void OnChatInputChanged(object sender, TextChangedEventArgs e)
    {
        ChatPlaceholder.Visibility = string.IsNullOrEmpty(ChatInputBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void OnQuickPrompt(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string prompt } && !string.IsNullOrWhiteSpace(prompt))
        {
            await _model.SendUserMessageAsync(prompt);
        }
    }

    private async Task SendInputAsync()
    {
        var text = ChatInputBox.Text.Trim();
        if (text.Length == 0 || _model.IsBusy)
        {
            return;
        }

        ChatInputBox.Text = string.Empty;
        await _model.SendUserMessageAsync(text);
    }

    private void OnToggleAiConfig(object sender, RoutedEventArgs e)
    {
        AiConfigDrawer.Visibility = AiConfigDrawer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (AiConfigDrawer.Visibility == Visibility.Visible)
        {
            LoadAiConfigIntoDrawer();
            AiConfigStatus.Text = string.Empty;
        }
    }

    private void OnSaveAiConfig(object sender, RoutedEventArgs e)
    {
        if (_assistant is null)
        {
            return;
        }

        var url = string.IsNullOrWhiteSpace(AiUrlBox.Text)
            ? AiAssistantConfig.DefaultDeepSeekUrl
            : AiUrlBox.Text.Trim();
        var model = string.IsNullOrWhiteSpace(AiModelBox.Text)
            ? AiAssistantConfig.DefaultDeepSeekModel
            : AiModelBox.Text.Trim();
        var key = AiKeyBox.Password.Trim();

        _assistant.UpdateConfig(new AiAssistantConfig(url, key, model));
        _model.NotifyAssistantModeChanged();
        AiConfigStatus.Text = string.IsNullOrEmpty(key) ? "已切回本地智能模式" : $"已保存，启用 {model}";
    }

    private void OnClearAiConfig(object sender, RoutedEventArgs e)
    {
        if (_assistant is null)
        {
            return;
        }

        AiKeyBox.Password = string.Empty;
        _assistant.UpdateConfig(new AiAssistantConfig(
            AiAssistantConfig.DefaultDeepSeekUrl,
            string.Empty,
            AiAssistantConfig.DefaultDeepSeekModel));
        _model.NotifyAssistantModeChanged();
        AiConfigStatus.Text = "已清空 Key，切回本地智能模式";
    }

    private void OnLocateFile(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string fullPath } || string.IsNullOrWhiteSpace(fullPath))
        {
            return;
        }

        try
        {
            if (File.Exists(fullPath) || Directory.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{fullPath}\"",
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception)
        {
        }
    }

    private void OnChooseAll(object sender, RoutedEventArgs e)
    {
        _model.ChooseAllOrdinary();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _model.ClearChosen();
    }

    private async void OnConfirm(object sender, RoutedEventArgs e)
    {
        await _model.CommitChosenAsync();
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

    private void LoadAiConfigIntoDrawer()
    {
        var cfg = _assistant?.Config ?? AiAssistantConfig.Load();
        AiUrlBox.Text = cfg.ApiUrl;
        AiModelBox.Text = cfg.Model;
        AiKeyBox.Password = cfg.ApiKey;
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CleanupPanelModel.SelectedDrive))
        {
            Dispatcher.BeginInvoke(SyncDriveSelectionFromModel);
        }
    }

    private void SyncDriveSelectionFromModel()
    {
        _syncingDrive = true;
        try
        {
            DriveBox.SelectedItem = _model.Drives.FirstOrDefault(drive =>
                string.Equals(drive.Root, _model.SelectedDrive, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _syncingDrive = false;
        }
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() => ChatScroll.ScrollToEnd()), DispatcherPriority.Background);
    }
}
