using System.ComponentModel;
using System.Windows;
using Rf1Launcher.UI.Services;
using Rf1Launcher.UI.ViewModels;

namespace Rf1Launcher.UI;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Closing += OnWindowClosing;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        var gameOrTaskActive = vm.Context.IsBusy;
        var dedicatedActive = vm.DedicatedServer.IsServerRunning;
        if (!gameOrTaskActive && !dedicatedActive)
        {
            return;
        }

        var loc = LocalizationService.Instance;
        var messageKey = (gameOrTaskActive, dedicatedActive) switch
        {
            (true, true) => "CloseConfirm_Both",
            (true, false) => "CloseConfirm_GameRunning",
            _ => "CloseConfirm_DedicatedRunning"
        };

        var result = MessageBox.Show(
            this,
            loc[messageKey],
            loc["CloseConfirm_Title"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (result != MessageBoxResult.Yes)
        {
            e.Cancel = true;
        }
    }
}
