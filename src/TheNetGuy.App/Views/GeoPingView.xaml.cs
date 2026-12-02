using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class GeoPingView : UserControl
{
    private readonly GeoPingViewModel _vm;

    public GeoPingView()
    {
        InitializeComponent();
        _vm = new GeoPingViewModel();
        DataContext = _vm;
    }

    private void Target_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsRunning)
            _ = _vm.RunGeoPingAsync();
    }
}
