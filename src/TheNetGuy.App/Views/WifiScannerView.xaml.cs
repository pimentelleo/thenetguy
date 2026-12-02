using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class WifiScannerView : UserControl
{
    public WifiScannerView()
    {
        InitializeComponent();
        DataContext = new WifiScannerViewModel();
    }
}
