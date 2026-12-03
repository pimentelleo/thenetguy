using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class MtrView : UserControl
{
    private readonly MtrViewModel _vm;

    public MtrView()
    {
        InitializeComponent();
        _vm = new MtrViewModel();
        DataContext = _vm;
    }

    private void Target_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsRunning)
            _ = _vm.StartAsync();
    }
}
