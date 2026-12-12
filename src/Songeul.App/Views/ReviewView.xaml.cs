using System.Windows.Controls;
using Songeul.App.ViewModels;

namespace Songeul.App.Views;

public partial class ReviewView : UserControl
{
    public ReviewView()
    {
        InitializeComponent();
        Original.RectDrawn += async rect =>
        {
            if (DataContext is ReviewViewModel vm) await vm.RecognizeBoxAsync(rect);
        };
    }
}
