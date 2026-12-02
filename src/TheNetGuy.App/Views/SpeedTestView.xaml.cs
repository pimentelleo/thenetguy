using System.Windows.Controls;
using TheNetGuy.App.ViewModels;

namespace TheNetGuy.App.Views;

public partial class SpeedTestView : UserControl
{
    public SpeedTestView()
    {
        InitializeComponent();
        DataContext = new SpeedTestViewModel();
    }
}
