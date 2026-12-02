using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class WhoisView : UserControl
{
    private readonly WhoisViewModel _vm;
    public WhoisView()
    {
        InitializeComponent();
        _vm = new WhoisViewModel();
        DataContext = _vm;
    }

    private void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsRunning)
            _ = _vm.QueryAsync();
    }
}
