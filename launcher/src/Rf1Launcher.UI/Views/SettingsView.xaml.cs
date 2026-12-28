using System.Windows.Controls;
using System.Windows.Input;
using Rf1Launcher.UI.ViewModels;

namespace Rf1Launcher.UI.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is SettingsViewModel vm && vm.IsListeningForBinding)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (vm.TryHandleKeyCapture(key))
            {
                e.Handled = true;
            }
        }
    }
}
