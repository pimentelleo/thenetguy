using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class BonjourView : UserControl
{
    public BonjourView()
    {
        InitializeComponent();
        DataContext = new BonjourViewModel();
    }
}
