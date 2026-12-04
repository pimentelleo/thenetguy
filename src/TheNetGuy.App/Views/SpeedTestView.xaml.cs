using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class SpeedTestView : UserControl
{
    private readonly SpeedTestViewModel _vm;

    public SpeedTestView()
    {
        InitializeComponent();
        _vm = new SpeedTestViewModel();
        DataContext = _vm;
    }

    private void PeerHost_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsRunning && _vm.IsLanClientRole)
            _ = _vm.StartAsync();
    }
}
