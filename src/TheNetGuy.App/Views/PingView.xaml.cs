using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class PingView : UserControl
{
    private readonly PingViewModel _vm;

    public PingView()
    {
        InitializeComponent();
        _vm = new PingViewModel();
        DataContext = _vm;
    }

    private void Target_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsRunning)
            _ = _vm.StartAsync();
    }
}
