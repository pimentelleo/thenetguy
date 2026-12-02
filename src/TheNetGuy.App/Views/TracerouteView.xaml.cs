using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class TracerouteView : UserControl
{
    private readonly TracerouteViewModel _vm;

    public TracerouteView()
    {
        InitializeComponent();
        _vm = new TracerouteViewModel();
        DataContext = _vm;
    }

    private void Target_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsRunning)
            _ = _vm.StartAsync();
    }
}
