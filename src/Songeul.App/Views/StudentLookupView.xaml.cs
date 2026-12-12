using System.Data;
using System.Windows;
using System.Windows.Controls;

namespace Songeul.App.Views;

public partial class StudentLookupView : UserControl
{
    public StudentLookupView() => InitializeComponent();

    /// <summary>제출 현황표의 열 머리글은 DataColumn.Caption(학생 번호·이름). 열 이름은 바인딩용 c0, c1…이다.</summary>
    private void OnStatusColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (sender is not DataGrid { ItemsSource: DataView view } || !view.Table!.Columns.Contains(e.PropertyName)) return;
        e.Column.Header = view.Table.Columns[e.PropertyName]!.Caption;
        if (e.PropertyName == "a")
        {
            e.Column.MinWidth = 160;
            return;
        }
        e.Column.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
        e.Column.MinWidth = 52;
        if (e.Column is DataGridTextColumn text)
            text.ElementStyle = new Style(typeof(TextBlock))
            {
                Setters = { new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center), new Setter(TextBlock.FontSizeProperty, 15.0) },
            };
    }
}
