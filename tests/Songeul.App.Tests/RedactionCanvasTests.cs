using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.App.Views;

namespace Songeul.App.Tests;

public class RedactionCanvasTests
{
    private sealed class ZoomSource : INotifyPropertyChanged
    {
        private double _zoom = 1;
        public double Zoom
        {
            get => _zoom;
            set { _zoom = value; Changed(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// 7단계 원본의 Ctrl+휠 확대: 마우스가 가리키던 원본 지점이 그 자리에 남고, 배율은 1~4배 안에 머물며,
    /// 화면의 ‘확대’ 막대와 같은 값(Zoom 바인딩)이 함께 바뀐다.
    /// </summary>
    [Fact]
    public void Wheel_zoom_keeps_the_point_under_the_mouse_and_updates_the_binding()
    {
        WpfThread.Run(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), $"songeul-rc-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            var png = Path.Combine(dir, "page.png");
            var bitmap = BitmapSource.Create(1000, 1400, 96, 96, PixelFormats.Gray8, null, new byte[1000 * 1400], 1000);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var f = File.Create(png)) encoder.Save(f);

            var source = new ZoomSource();
            var canvas = new RedactionCanvas { ImagePath = png, WheelZoom = true, DrawBoxes = false };
            canvas.SetBinding(RedactionCanvas.ZoomProperty, new Binding(nameof(ZoomSource.Zoom)) { Source = source });
            var window = new Window { Content = canvas, Width = 520, Height = 640, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -10000 };
            window.Show();
            window.UpdateLayout();
            var image = FindAll<Image>(canvas).Single();
            var view = FindAll<ScrollViewer>(canvas).Single();

            var anchor = new Point(canvas.ActualWidth * 0.7, canvas.ActualHeight * 0.6);
            var before = canvas.TranslatePoint(anchor, image);
            canvas.ZoomAt(canvas.Zoom * RedactionCanvas.ZoomStep * RedactionCanvas.ZoomStep, anchor);
            window.UpdateLayout();

            Assert.Equal(RedactionCanvas.ZoomStep * RedactionCanvas.ZoomStep, canvas.Zoom, 3);
            Assert.Equal(canvas.Zoom, source.Zoom, 3);   // 바인딩이 끊기지 않고 막대 값도 바뀐다
            Assert.True(view.ScrollableHeight > 0);
            var after = canvas.TranslatePoint(anchor, image);
            Assert.Equal(before.X, after.X, 2);
            Assert.Equal(before.Y, after.Y, 2);

            canvas.ZoomAt(100, anchor);
            Assert.Equal(RedactionCanvas.MaxZoom, canvas.Zoom);
            canvas.ZoomAt(0.1, anchor);
            window.UpdateLayout();
            Assert.Equal(RedactionCanvas.MinZoom, canvas.Zoom);
            Assert.Equal(RedactionCanvas.MinZoom, source.Zoom);

            // 막대(바인딩)로 바꾼 값도 그대로 따른다.
            source.Zoom = 2;
            Assert.Equal(2, canvas.Zoom);
            window.Close();
            Directory.Delete(dir, recursive: true);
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
