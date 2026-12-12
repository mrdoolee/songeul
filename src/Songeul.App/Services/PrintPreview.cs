using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Songeul.App.Services;

public interface IPrintPreview
{
    void Show(FixedDocument document, string title);
}

/// <summary>인쇄 미리보기 창(인쇄 단추 포함). Microsoft Print to PDF로 PDF도 저장할 수 있다.</summary>
public sealed class PrintPreview : IPrintPreview
{
    public void Show(FixedDocument document, string title)
    {
        var window = new Window
        {
            Title = title,
            Width = 900,
            Height = 1000,
            Owner = Application.Current?.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DocumentViewer { Document = document },
        };
        // 모달로 띄운다(미리보기를 연 채 링크를 갱신해 옛 카드를 인쇄하지 않게).
        window.ShowDialog();
    }
}
