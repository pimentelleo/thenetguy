using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class NetworkUsageView : UserControl
{
    public NetworkUsageView()
    {
        InitializeComponent();
        DataContext = new NetworkUsageViewModel();
    }
}
