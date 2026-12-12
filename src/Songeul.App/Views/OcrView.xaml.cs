using System.Windows.Controls;
using Songeul.App.ViewModels;

namespace Songeul.App.Views;

public partial class OcrView : UserControl
{
    public OcrView()
    {
        InitializeComponent();
        Preview.RectDrawn += rect => (DataContext as OcrViewModel)?.AddExtraRect(rect);
    }
}
