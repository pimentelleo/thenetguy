using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class LanScannerView : UserControl
{
    public LanScannerView()
    {
        InitializeComponent();
        DataContext = new LanScannerViewModel();
    }
}
