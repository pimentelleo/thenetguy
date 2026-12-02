using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class DnsLookupView : UserControl
{
    private readonly DnsLookupViewModel _vm;
    public DnsLookupView()
    {
        InitializeComponent();
        _vm = new DnsLookupViewModel();
        DataContext = _vm;
    }

    private void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsRunning)
            _ = _vm.LookupAsync();
    }
}
