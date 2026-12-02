using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class IpCalculatorView : UserControl
{
    public IpCalculatorView()
    {
        InitializeComponent();
        DataContext = new IpCalculatorViewModel();
    }
}
