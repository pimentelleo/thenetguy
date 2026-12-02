using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class WatcherView : UserControl
{
    public WatcherView()
    {
        InitializeComponent();
        DataContext = new WatcherViewModel();
    }
}
