using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class SubnetScannerView : UserControl
{
    public SubnetScannerView()
    {
        InitializeComponent();
        DataContext = new SubnetScannerViewModel();
    }
}
