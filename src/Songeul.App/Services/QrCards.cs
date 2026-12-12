using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.Core.Domain;
using QRCoder;

namespace Songeul.App.Services;

/// <summary>카드 한 장: 학생과 그 학생의 현재 조회 링크.</summary>
public sealed record QrCard(RosterEntry Student, string Link);

/// <summary>
/// 학생 조회 QR 카드 인쇄 문서. A4 세로 한 장에 가로 2열 × 세로 5행(최대 10장). 학생 정보는 카드 글자에만 쓰고 QR에는 링크만 넣는다.
/// </summary>
public static class QrCards
{
    public const int PerPage = 10;
    private const double Mm = 96 / 25.4;
    private const double PageWidth = 210 * Mm;
    private const double PageHeight = 297 * Mm;
    private const double Margin = 10 * Mm;

    /// <summary>학년·반·번호. 번호를 모르면(학번만 있는 명단) 학번을 대신 쓴다. 학번 끝자리로 번호를 짐작하지 않는다.</summary>
    public static string Caption(RosterEntry s)
        => $"{(s.Grade is int g ? $"{g}학년 " : "")}{(s.ClassNo is int c ? $"{c}반 " : $"{s.ClassLabel} ")}{(s.Number is int n ? $"{n}번" : $"학번 {s.StudentNumber}")}".Trim();

    public static BitmapSource QrImage(string link)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(10);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static FixedDocument Build(IReadOnlyList<QrCard> cards)
    {
        var doc = new FixedDocument();
        doc.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);
        for (var start = 0; start < Math.Max(1, cards.Count); start += PerPage)
        {
            var page = new FixedPage { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
            var grid = new Grid { Width = PageWidth - 2 * Margin, Height = PageHeight - 2 * Margin };
            for (var c = 0; c < 2; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (var r = 0; r < 5; r++) grid.RowDefinitions.Add(new RowDefinition());
            for (var i = 0; i < PerPage && start + i < cards.Count; i++)
            {
                var cell = Card(cards[start + i]);
                Grid.SetColumn(cell, i % 2);
                Grid.SetRow(cell, i / 2);
                grid.Children.Add(cell);
            }
            FixedPage.SetLeft(grid, Margin);
            FixedPage.SetTop(grid, Margin);
            page.Children.Add(grid);
            var content = new PageContent();
            ((System.Windows.Markup.IAddChild)content).AddChild(page);
            doc.Pages.Add(content);
        }
        return doc;
    }

    private static Border Card(QrCard card)
    {
        var navy = new SolidColorBrush(Color.FromRgb(0x12, 0x30, 0x4F));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4 * Mm, 0, 2 * Mm, 0) };
        TextElement.SetFontFamily(text, new FontFamily("Malgun Gothic"));
        text.Children.Add(new TextBlock { Text = "과제 제출 현황 조회", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x74, 0x77, 0x7E)) });
        text.Children.Add(new TextBlock { Text = Caption(card.Student), FontSize = 15, Margin = new Thickness(0, 4, 0, 0), Foreground = navy });
        text.Children.Add(new TextBlock { Text = card.Student.Name, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = navy, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = "휴대폰 카메라로 QR을 비추세요.", FontSize = 10, Margin = new Thickness(0, 6, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x74, 0x77, 0x7E)), TextWrapping = TextWrapping.Wrap });
        var qr = new Image { Source = QrImage(card.Link), Width = 34 * Mm, Height = 34 * Mm, Margin = new Thickness(0, 0, 4 * Mm, 0) };
        RenderOptions.SetBitmapScalingMode(qr, BitmapScalingMode.NearestNeighbor);
        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(qr, Dock.Right);
        dock.Children.Add(qr);
        dock.Children.Add(text);
        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0xD0, 0xDA)),
            BorderThickness = new Thickness(0.8),
            Margin = new Thickness(1.5 * Mm),
            CornerRadius = new CornerRadius(3 * Mm),
            Child = dock,
            ClipToBounds = true,
        };
    }
}
