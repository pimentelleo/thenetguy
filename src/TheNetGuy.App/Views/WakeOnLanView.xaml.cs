using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class WakeOnLanView : UserControl
{
    public WakeOnLanView()
    {
        InitializeComponent();
        DataContext = new WakeOnLanViewModel();
    }
}
