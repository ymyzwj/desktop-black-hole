using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopBlackHole.Core.Cleanup;

namespace DesktopBlackHole.App;

public partial class QuantumCleanupWindow : Window
{
    private readonly CleanupPanelModel _model;

    public QuantumCleanupWindow(CleanupPanelModel model)
    {
        _model = model;
        InitializeComponent();
        DataContext = model;
        DriveBox.ItemsSource = model.Drives;
        DriveBox.SelectedItem = model.Drives.FirstOrDefault(drive =>
            string.Equals(drive.Root, model.SelectedDrive, StringComparison.OrdinalIgnoreCase));
    }

    private void OnDriveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DriveBox.SelectedItem is DriveChoice drive)
        {
            _model.SelectedDrive = drive.Root;
        }
    }

    private void OnScan(object sender, RoutedEventArgs e)
    {
        _model.Scan();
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
}
