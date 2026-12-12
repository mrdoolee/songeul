using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.App.ViewModels;
using Songeul.App.Views;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.Tests;

public class RegionEditorTests
{
    /// <summary>300 DPI 이미지도 입력 캔버스와 같은 픽셀 크기로 그려져야 끈 영역이 실제 쪽 비율과 맞는다.</summary>
    [Fact]
    public void High_dpi_image_fills_the_drag_surface()
    {
        WpfThread.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), $"songeul-re-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            var png = Path.Combine(dir, "hi-dpi.png");
            var bitmap = BitmapSource.Create(600, 300, 300, 300, PixelFormats.Gray8, null, new byte[600 * 300], 600);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var f = File.Create(png)) encoder.Save(f);

            var db = new Database(Path.Combine(dir, "app.db"));
            db.Migrate();
            var vm = new AssignmentsViewModel(new AssignmentRepository(db), new RosterRepository(db), new FakeDialogs(), dir)
            {
                ReferenceImagePath = png,
            };
            var editor = new RegionEditor { DataContext = vm, Width = 600, Height = 300 };
            editor.Measure(new Size(600, 300));
            editor.Arrange(new Rect(0, 0, 600, 300));
            editor.UpdateLayout();

            var image = FindAll<Image>(editor).Single();
            var input = FindAll<Canvas>(editor).Single(c => c.Background is not null);
            Assert.Equal(input.Width, image.ActualWidth, 1);
            Assert.Equal(input.Height, image.ActualHeight, 1);
            Assert.Equal(600, input.Width, 1);
        });
    }

    /// <summary>확대하면 쪽이 커지고 스크롤이 생긴다. 맞춤으로 돌아가면 쪽 전체가 다시 들어오고 배율은 범위 안에 머문다.</summary>
    [Fact]
    public void Zoom_enlarges_the_page_and_fit_restores_it()
    {
        WpfThread.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), $"songeul-re-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            var png = Path.Combine(dir, "page.png");
            var bitmap = BitmapSource.Create(1000, 1400, 96, 96, PixelFormats.Gray8, null, new byte[1000 * 1400], 1000);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var f = File.Create(png)) encoder.Save(f);

            var db = new Database(Path.Combine(dir, "app.db"));
            db.Migrate();
            var vm = new AssignmentsViewModel(new AssignmentRepository(db), new RosterRepository(db), new FakeDialogs(), dir)
            {
                ReferenceImagePath = png,
            };
            var window = new Window { Content = new RegionEditor { DataContext = vm }, Width = 520, Height = 640, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -10000 };
            window.Show();
            window.UpdateLayout();
            var editor = (RegionEditor)window.Content;
            var view = FindAll<ScrollViewer>(editor).Single();
            var image = FindAll<Image>(editor).Single();

            Assert.Equal(1, editor.Zoom);
            Assert.Equal(0, view.ScrollableWidth, 1);
            Assert.Equal(0, view.ScrollableHeight, 1);
            var fitWidth = image.TransformToAncestor(view).TransformBounds(new Rect(0, 0, 1000, 1400)).Width;

            editor.SetZoom(3);
            window.UpdateLayout();
            Assert.Equal(3, editor.Zoom);
            Assert.True(view.ScrollableWidth > 0 && view.ScrollableHeight > 0);
            Assert.Equal(fitWidth * 3, image.TransformToAncestor(view).TransformBounds(new Rect(0, 0, 1000, 1400)).Width, 1);
            // 입력 캔버스는 여전히 이미지 픽셀 좌표를 쓴다(그린 영역 비율이 배율과 상관없다).
            Assert.Equal(1000, FindAll<Canvas>(editor).Single(c => c.Background is not null).Width, 1);

            editor.SetZoom(100);
            Assert.Equal(RegionEditor.MaxZoom, editor.Zoom);
            editor.SetZoom(0.1);
            window.UpdateLayout();
            Assert.Equal(RegionEditor.MinZoom, editor.Zoom);
            Assert.Equal(0, view.ScrollableWidth, 1);

            // 확대한 채 없는 파일로 바꾸면 빈 면이 스크롤·휠을 잡지 않는다.
            editor.SetZoom(3);
            vm.ReferenceImagePath = Path.Combine(dir, "missing.png");
            window.UpdateLayout();
            Assert.Equal(Visibility.Collapsed, view.Visibility);
            window.Close();
        });
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
