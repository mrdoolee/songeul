using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Songeul.App.ViewModels;
using Songeul.Core.Assignments;

namespace Songeul.App.Views;

/// <summary>
/// 제거본 미리보기. 이미지 위를 끌면 비율 사각형을 RectDrawn으로 알린다. 교사가 더한 영역은 점선으로 보인다.
/// DrawBoxes가 false면 왼쪽 끌기로 확대한 이미지를 옮겨 본다. 오른쪽·가운데 단추 끌기는 언제나 옮긴다.
/// WheelZoom이 true면 Ctrl을 누른 채 휠을 돌려 마우스가 있는 곳을 중심으로 확대·축소한다(Zoom 바인딩에도 반영).
/// </summary>
public sealed class RedactionCanvas : Border
{
    public static readonly DependencyProperty ImagePathProperty = DependencyProperty.Register(
        nameof(ImagePath), typeof(string), typeof(RedactionCanvas), new PropertyMetadata(null, (d, _) => ((RedactionCanvas)d).Load()));

    public static readonly DependencyProperty ExtraRectsProperty = DependencyProperty.Register(
        nameof(ExtraRects), typeof(IEnumerable<NormalizedRect>), typeof(RedactionCanvas), new PropertyMetadata(null, (d, _) => ((RedactionCanvas)d).Redraw()));

    /// <summary>같은 경로의 파일을 다시 만들었을 때 다시 읽도록 바뀌는 값(예: 선택한 행 객체).</summary>
    public static readonly DependencyProperty RevisionProperty = DependencyProperty.Register(
        nameof(Revision), typeof(object), typeof(RedactionCanvas), new PropertyMetadata(null, (d, _) => ((RedactionCanvas)d).Load()));

    public object? Revision
    {
        get => GetValue(RevisionProperty);
        set => SetValue(RevisionProperty, value);
    }

    public string? ImagePath
    {
        get => (string?)GetValue(ImagePathProperty);
        set => SetValue(ImagePathProperty, value);
    }

    public IEnumerable<NormalizedRect>? ExtraRects
    {
        get => (IEnumerable<NormalizedRect>?)GetValue(ExtraRectsProperty);
        set => SetValue(ExtraRectsProperty, value);
    }

    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(RedactionCanvas),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((RedactionCanvas)d).ApplyZoom()));

    /// <summary>Ctrl+휠 확대 범위와 한 칸의 배율.</summary>
    public const double MinZoom = 1, MaxZoom = 4, ZoomStep = 1.25;

    public static readonly DependencyProperty WheelZoomProperty = DependencyProperty.Register(
        nameof(WheelZoom), typeof(bool), typeof(RedactionCanvas), new PropertyMetadata(false));

    /// <summary>true면 Ctrl+휠로 확대·축소한다.</summary>
    public bool WheelZoom
    {
        get => (bool)GetValue(WheelZoomProperty);
        set => SetValue(WheelZoomProperty, value);
    }

    /// <summary>
    /// 배율을 바꾼다. anchor(이 컨트롤 좌표)가 가리키던 이미지 지점이 그 자리에 남게 스크롤을 옮긴다.
    /// 바인딩을 끊지 않도록 SetCurrentValue로 바꾼다.
    /// </summary>
    public void ZoomAt(double zoom, Point anchor)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (_image.Source is null || Math.Abs(zoom - Zoom) < 0.0001) return;
        var at = TranslatePoint(anchor, _scroll);
        var target = _scroll.TranslatePoint(at, _surface);
        SetCurrentValue(ZoomProperty, zoom);
        _scroll.UpdateLayout();
        var now = _surface.TranslatePoint(target, _scroll);
        _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + now.X - at.X);
        _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + now.Y - at.Y);
    }

    private void OnZoomWheel(object sender, MouseWheelEventArgs e)
    {
        if (!WheelZoom || _image.Source is null) return;
        // 끌어 옮기는 중에는 휠을 받지 않는다(이동 기준 위치가 어긋나지 않게).
        if (_pan is not null) { e.Handled = true; return; }
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        e.Handled = true;
        ZoomAt(e.Delta > 0 ? Zoom * ZoomStep : Zoom / ZoomStep, e.GetPosition(this));
    }

    /// <summary>1이면 칸에 맞춤, 그보다 크면 확대해 스크롤한다.</summary>
    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public static readonly DependencyProperty DrawBoxesProperty = DependencyProperty.Register(
        nameof(DrawBoxes), typeof(bool), typeof(RedactionCanvas), new PropertyMetadata(true, (d, _) => ((RedactionCanvas)d).UpdateCursor()));

    /// <summary>true면 왼쪽 끌기로 박스를 그리고, false면 왼쪽 끌기로 이미지를 옮긴다.</summary>
    public bool DrawBoxes
    {
        get => (bool)GetValue(DrawBoxesProperty);
        set => SetValue(DrawBoxesProperty, value);
    }

    public event Action<NormalizedRect>? RectDrawn;

    /// <summary>옮기기 시작한 마우스 자리와 그때의 스크롤 위치.</summary>
    private (Point Mouse, double Horizontal, double Vertical)? _pan;

    /// <summary>옮기기를 시작한 버튼(그 버튼을 뗄 때만 끝낸다).</summary>
    private MouseButton _panButton;

    private void UpdateCursor() => _input.Cursor = DrawBoxes ? Cursors.Cross : Cursors.SizeAll;

    private void StartPan(MouseButtonEventArgs e)
    {
        _pan = (e.GetPosition(this), _scroll.HorizontalOffset, _scroll.VerticalOffset);
        _panButton = e.ChangedButton;
        _input.CaptureMouse();
        e.Handled = true;
    }

    private void EndPan()
    {
        if (_pan is null) return;
        _pan = null;
        _input.ReleaseMouseCapture();
    }

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Canvas _input = new() { Background = Brushes.Transparent };
    private readonly Grid _surface = new();
    private readonly TextBlock _hint = new()
    {
        Text = "왼쪽에서 쪽을 고르세요. 제거본이 없으면 ‘제거본 만들기’를 누르세요.",
        Foreground = new SolidColorBrush(Color.FromRgb(0x74, 0x77, 0x7E)),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(16),
    };
    private readonly Rectangle _rubber = new() { Stroke = Brushes.OrangeRed, StrokeThickness = 4, StrokeDashArray = [4, 2], Visibility = Visibility.Collapsed };
    private Point? _start;
    private readonly Viewbox _viewbox;
    private readonly ScrollViewer _scroll;

    private void ApplyZoom()
    {
        if (Zoom <= 1.0001 || ActualWidth <= 0)
        {
            _viewbox.Width = double.NaN;
            _viewbox.Height = double.NaN;
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            return;
        }
        _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _viewbox.Width = Math.Max(1, ActualWidth - 20) * Zoom;
        _viewbox.Height = double.NaN;
    }

    public RedactionCanvas()
    {
        Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xF8));
        CornerRadius = new CornerRadius(10);
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
        BorderThickness = new Thickness(1);
        _input.Children.Add(_rubber);
        _surface.Children.Add(_image);
        _surface.Children.Add(_overlay);
        _surface.Children.Add(_input);
        var root = new Grid();
        root.Children.Add(_hint);
        _viewbox = new Viewbox { Stretch = Stretch.Uniform, Child = _surface, Margin = new Thickness(6) };
        _scroll = new ScrollViewer { Content = _viewbox, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(_scroll);
        Child = root;
        SizeChanged += (_, _) => ApplyZoom();
        PreviewMouseWheel += OnZoomWheel;
        UpdateCursor();
        _input.MouseDown += (_, e) =>
        {
            if (_image.Source is null || e.ChangedButton is not (MouseButton.Right or MouseButton.Middle)) return;
            if (_start is not null || _pan is not null) return;   // 한 번에 한 가지만(박스를 그리는 중이면 옮기지 않는다)
            StartPan(e);
        };
        _input.MouseUp += (_, e) =>
        {
            if (_pan is not null && e.ChangedButton == _panButton) EndPan();
        };
        _input.LostMouseCapture += (_, _) =>
        {
            _pan = null;
            _start = null;
            _rubber.Visibility = Visibility.Collapsed;
        };
        _input.MouseLeftButtonDown += (_, e) =>
        {
            if (_image.Source is null || _pan is not null) return;
            if (!DrawBoxes)
            {
                StartPan(e);
                return;
            }
            _start = e.GetPosition(_input);
            _input.CaptureMouse();
            _rubber.Visibility = Visibility.Visible;
            Place(_rubber, new Rect(_start.Value, _start.Value));
        };
        _input.MouseMove += (_, e) =>
        {
            if (_pan is var (mouse, h, v))
            {
                var now = e.GetPosition(this);
                _scroll.ScrollToHorizontalOffset(h - (now.X - mouse.X));
                _scroll.ScrollToVerticalOffset(v - (now.Y - mouse.Y));
                return;
            }
            if (_start is Point s) Place(_rubber, new Rect(s, e.GetPosition(_input)));
        };
        _input.MouseLeftButtonUp += (_, e) =>
        {
            if (_pan is not null) return;   // 옮기기는 시작한 버튼을 뗄 때 MouseUp에서 끝낸다
            if (_start is not Point s) return;
            _start = null;
            _input.ReleaseMouseCapture();
            _rubber.Visibility = Visibility.Collapsed;
            var p = e.GetPosition(_input);
            var rect = RegionGeometry.ToNormalized(s.X, s.Y, p.X - s.X, p.Y - s.Y, _surface.Width, _surface.Height);
            if (rect is not null && rect.Width * _surface.Width > 6 && rect.Height * _surface.Height > 6) RectDrawn?.Invoke(rect);
        };
    }

    private static void Place(Rectangle r, Rect rect)
    {
        Canvas.SetLeft(r, rect.X);
        Canvas.SetTop(r, rect.Y);
        r.Width = rect.Width;
        r.Height = rect.Height;
    }

    private void Load()
    {
        _image.Source = null;
        _hint.Visibility = Visibility.Visible;
        if (ImagePath is not string path || !File.Exists(path))
        {
            Redraw();
            return;
        }
        try
        {
            // EXIF 방향을 반영해 읽는다(제거본·식별 칸과 같은 좌표계).
            var (w, h, bgra) = Songeul.Infrastructure.Ocr.Redactor.DecodeUpright(path);
            var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bgra, w * 4);
            bitmap.Freeze();
            _image.Source = bitmap;
            _surface.Width = _image.Width = _input.Width = _overlay.Width = w;
            _surface.Height = _image.Height = _input.Height = _overlay.Height = h;
            _hint.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or UriFormatException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            _hint.Text = "제거본 이미지를 열 수 없습니다. 제거본을 다시 만드세요.";
        }
        Redraw();
    }

    private void Redraw()
    {
        _overlay.Children.Clear();
        if (_image.Source is null) return;
        foreach (var r in ExtraRects ?? [])
        {
            var shape = new Rectangle { Stroke = Brushes.OrangeRed, StrokeThickness = 4, StrokeDashArray = [4, 2] };
            Place(shape, new Rect(r.X * _surface.Width, r.Y * _surface.Height, r.Width * _surface.Width, r.Height * _surface.Height));
            _overlay.Children.Add(shape);
        }
    }
}
