using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class IperfView : UserControl
{
    public IperfView()
    {
        InitializeComponent();
        DataContext = new IperfViewModel();
    }
}
