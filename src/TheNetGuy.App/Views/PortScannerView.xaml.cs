using System.Windows.Controls;
using System.Windows.Input;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class PortScannerView : UserControl
{
    private readonly PortScannerViewModel _vm;
    public PortScannerView()
    {
        InitializeComponent();
        _vm = new PortScannerViewModel();
        DataContext = _vm;
    }

    private void Target_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_vm.IsScanning)
            _ = _vm.StartScanAsync();
    }
}
