using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Rf1Launcher.UI.ViewModels;

namespace Rf1Launcher.UI.Views;

public partial class MultiplayerView : UserControl
{
    private MultiplayerViewModel? _subscribedVm;
    private bool _syncingPassword;

    public MultiplayerView()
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

        if (e.NewValue is MultiplayerViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MultiplayerViewModel.JoinPassword) &&
            _subscribedVm is not null &&
            string.IsNullOrEmpty(_subscribedVm.JoinPassword) &&
            !string.IsNullOrEmpty(JoinPasswordBox.Password))
        {
            _syncingPassword = true;
            try
            {
                JoinPasswordBox.Clear();
            }
            finally
            {
                _syncingPassword = false;
            }
        }
    }

    private void JoinPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword)
        {
            return;
        }

        if (DataContext is MultiplayerViewModel vm && sender is PasswordBox pb)
        {
            vm.JoinPassword = pb.Password;
        }
    }
}
