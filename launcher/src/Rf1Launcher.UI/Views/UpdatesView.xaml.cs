using System.Windows;
using System.Windows.Controls;

namespace Rf1Launcher.UI.Views;

public sealed class UpdatesBindingProxy : Freezable
{
    protected override Freezable CreateInstanceCore() => new UpdatesBindingProxy();

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(UpdatesBindingProxy), new UIPropertyMetadata(null));
}

public partial class UpdatesView : UserControl
{
    public UpdatesView()
    {
        InitializeComponent();
    }
}
