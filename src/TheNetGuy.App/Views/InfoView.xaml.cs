using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class InfoView : UserControl
{
    public InfoView()
    {
        InitializeComponent();
        DataContext = new InfoViewModel();
    }
}
