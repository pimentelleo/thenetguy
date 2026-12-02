using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class UpnpScannerView : UserControl
{
    public UpnpScannerView()
    {
        InitializeComponent();
        DataContext = new UpnpScannerViewModel();
    }
}
