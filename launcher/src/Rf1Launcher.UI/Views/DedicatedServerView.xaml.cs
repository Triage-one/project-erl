using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Rf1Launcher.UI.ViewModels;

namespace Rf1Launcher.UI.Views;

public partial class DedicatedServerView : UserControl
{
    private DedicatedServerViewModel? _subscribedVm;
    private bool _syncingPassword;

    public DedicatedServerView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= ViewModel_PropertyChanged;
            _subscribedVm = null;
        }

        if (e.NewValue is DedicatedServerViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += ViewModel_PropertyChanged;
            if (!string.Equals(ManualPasswordBox.Password, vm.ManualJoinPassword, StringComparison.Ordinal))
            {
                _syncingPassword = true;
                try
                {
                    ManualPasswordBox.Password = vm.ManualJoinPassword ?? string.Empty;
                }
                finally
                {
                    _syncingPassword = false;
                }
            }
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DedicatedServerViewModel.ManualJoinPassword) &&
            _subscribedVm is not null &&
            string.IsNullOrEmpty(_subscribedVm.ManualJoinPassword) &&
            !string.IsNullOrEmpty(ManualPasswordBox.Password))
        {
            _syncingPassword = true;
            try
            {
                ManualPasswordBox.Clear();
            }
            finally
            {
                _syncingPassword = false;
            }
        }
    }

    private void ManualPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword)
        {
            return;
        }

        if (DataContext is DedicatedServerViewModel vm && sender is PasswordBox pb)
        {
            vm.ManualJoinPassword = pb.Password;
        }
    }
}
