using System.Collections.Specialized;
using System.ComponentModel;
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

/// <summary>편집기에서 끌어서 그리는 것: 식별 칸·개인정보 영역, 또는 문항 자리.</summary>
public enum RegionEditorMode { Regions, Questions }

/// <summary>
/// 기준 스캔 이미지 위에 식별 칸·개인정보 영역(또는 문항 자리)을 끌어서 그리는 편집기. 현재 쪽(CurrentPageIndex)의 것만 보인다.
/// 문항 모드에서는 식별 칸·개인정보 영역을 옅게 함께 보인다.
/// 쪽 전체가 보이는 크기(맞춤)에서 시작하고, Ctrl+휠이나 [+]/[−]로 확대해 작은 칸도 정확히 그린다.
/// 확대하면 휠·스크롤바·오른쪽 버튼 끌기로 화면을 움직인다.
/// </summary>
public partial class RegionEditor : UserControl
{
    public static readonly DependencyProperty ModeProperty =
        DependencyProperty.Register(nameof(Mode), typeof(RegionEditorMode), typeof(RegionEditor),
            new PropertyMetadata(RegionEditorMode.Regions, (d, _) => ((RegionEditor)d).Redraw()));

    public RegionEditorMode Mode { get => (RegionEditorMode)GetValue(ModeProperty); set => SetValue(ModeProperty, value); }

    /// <summary>맞춤 크기에 곱하는 확대 배율의 범위와 한 단계.</summary>
    public const double MinZoom = 1, MaxZoom = 8, ZoomStep = 1.25;

    private AssignmentsViewModel? _vm;
    private Point? _start;
    private Point? _panFrom;
    private Point _panOffset;
    private readonly List<QuestionItem> _watchedQuestions = [];

    public RegionEditor()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as AssignmentsViewModel);
        // 안쪽 스크롤보다 먼저 받아야 Ctrl+휠이 스크롤이나 바깥 페이지로 새지 않는다.
        PreviewMouseWheel += OnZoomWheel;
        // 다른 곳이 마우스를 가져가면(창 전환 등) 하던 그리기·이동을 버린다. 남은 점선이 다음 클릭을 망치지 않게 한다.
        Input.LostMouseCapture += (_, _) => CancelDrawing();
        View.LostMouseCapture += (_, _) => EndPan();
    }

    private void CancelDrawing()
    {
        _start = null;
        Rubber.Visibility = Visibility.Collapsed;
    }

    /// <summary>맞춤 크기 대비 확대 배율(1 = 쪽 전체가 보임).</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>맞춤 크기에서 이미지 픽셀 하나가 화면에서 차지하는 크기.</summary>
    private double FitScale
    {
        get
        {
            if (PageImage.Source is not BitmapSource image || image.PixelWidth == 0 || image.PixelHeight == 0) return 1;
            var w = Math.Max(1, View.ActualWidth - 2);
            var h = Math.Max(1, View.ActualHeight - 2);
            if (View.ActualWidth < 1 || View.ActualHeight < 1) return 1;
            return Math.Min(w / image.PixelWidth, h / image.PixelHeight);
        }
    }

    /// <summary>배율을 바꾼다. anchor(편집기 화면 좌표)가 가리키던 이미지 지점이 그 자리에 남게 스크롤을 옮긴다.</summary>
    public void SetZoom(double zoom, Point? anchor = null)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        var at = anchor ?? new Point(View.ActualWidth / 2, View.ActualHeight / 2);
        var target = View.TranslatePoint(at, Surface);
        Zoom = zoom;
        ApplyScale();
        if (PageImage.Source is null) return;
        View.UpdateLayout();
        var now = Surface.TranslatePoint(target, View);
        View.ScrollToHorizontalOffset(View.HorizontalOffset + now.X - at.X);
        View.ScrollToVerticalOffset(View.VerticalOffset + now.Y - at.Y);
    }

    private void ApplyScale()
    {
        var scale = FitScale * Zoom;
        Scale.ScaleX = Scale.ScaleY = scale;
        ZoomText.Text = $"{Zoom * 100:0}%";
        ZoomOutButton.IsEnabled = Zoom > MinZoom;
        ZoomInButton.IsEnabled = Zoom < MaxZoom;
        var shown = PageImage.Source is null ? Visibility.Collapsed : Visibility.Visible;
        ZoomBar.Visibility = shown;
        // 이미지가 없으면 지난 쪽 크기의 빈 면이 스크롤·휠을 잡지 않게 감춘다.
        View.Visibility = shown;
    }

    private void OnViewSizeChanged(object sender, SizeChangedEventArgs e) => ApplyScale();

    private void OnZoomWheel(object sender, MouseWheelEventArgs e)
    {
        // 끌어 옮기는 중에는 휠을 받지 않는다(이동 기준 위치가 어긋나지 않게).
        if (_panFrom is not null) { e.Handled = true; return; }
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || PageImage.Source is null) return;
        e.Handled = true;
        SetZoom(e.Delta > 0 ? Zoom * ZoomStep : Zoom / ZoomStep, e.GetPosition(View));
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => SetZoom(Zoom * ZoomStep);

    private void OnZoomOut(object sender, RoutedEventArgs e) => SetZoom(Zoom / ZoomStep);

    private void OnZoomFit(object sender, RoutedEventArgs e) => SetZoom(MinZoom);

    /// <summary>확대한 쪽을 오른쪽 버튼으로 끌어 움직인다(왼쪽 버튼은 영역 그리기).</summary>
    private void OnPanStart(object sender, MouseButtonEventArgs e)
    {
        if (_start is not null || (View.ScrollableWidth <= 0 && View.ScrollableHeight <= 0)) return;   // 그리는 중에는 옮기지 않는다
        _panFrom = e.GetPosition(View);
        _panOffset = new Point(View.HorizontalOffset, View.VerticalOffset);
        View.CaptureMouse();
        View.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (_panFrom is not Point from) return;
        // 요청한 위치를 직접 따라간다. 빠르게 끌어 스크롤 반영이 밀려도 거리가 빠지지 않고,
        // 끝에 닿은 만큼은 버려서 되돌아 끌면 바로 움직인다.
        var now = e.GetPosition(View);
        _panOffset = new Point(
            Math.Clamp(_panOffset.X - (now.X - from.X), 0, View.ScrollableWidth),
            Math.Clamp(_panOffset.Y - (now.Y - from.Y), 0, View.ScrollableHeight));
        _panFrom = now;
        View.ScrollToHorizontalOffset(_panOffset.X);
        View.ScrollToVerticalOffset(_panOffset.Y);
    }

    private void OnPanEnd(object sender, MouseButtonEventArgs e)
    {
        if (_panFrom is null) return;
        e.Handled = true;
        View.ReleaseMouseCapture();
        EndPan();
    }

    private void EndPan()
    {
        _panFrom = null;
        View.Cursor = null;
    }

    private void Attach(AssignmentsViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.Regions.CollectionChanged -= OnRegionsChanged;
            _vm.Questions.CollectionChanged -= OnQuestionsChanged;
        }
        WatchQuestions(null);
        _vm = vm;
        if (_vm is null) return;
        _vm.PropertyChanged += OnVmChanged;
        _vm.Regions.CollectionChanged += OnRegionsChanged;
        _vm.Questions.CollectionChanged += OnQuestionsChanged;
        WatchQuestions(_vm.Questions);
        LoadImage(_vm.ReferenceImagePath);
        Redraw();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AssignmentsViewModel.ReferenceImagePath)) LoadImage(_vm?.ReferenceImagePath);
        if (e.PropertyName is nameof(AssignmentsViewModel.CurrentPageIndex) or nameof(AssignmentsViewModel.ReferenceImagePath)) Redraw();
    }

    private void OnRegionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Redraw();

    private void OnQuestionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        WatchQuestions(_vm?.Questions);
        Redraw();
    }

    /// <summary>문항 이름·자리가 바뀌면 다시 그리도록 문항마다 구독한다.</summary>
    private void WatchQuestions(IEnumerable<QuestionItem>? questions)
    {
        foreach (var q in _watchedQuestions) q.PropertyChanged -= OnQuestionChanged;
        _watchedQuestions.Clear();
        if (questions is null) return;
        _watchedQuestions.AddRange(questions);
        foreach (var q in _watchedQuestions) q.PropertyChanged += OnQuestionChanged;
    }

    private void OnQuestionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QuestionItem.Area) or nameof(QuestionItem.Label)) Redraw();
    }

    private void LoadImage(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            PageImage.Source = null;
            Hint.Visibility = Visibility.Visible;
            ApplyScale();
            return;
        }
        // EXIF 방향대로 세워 읽어야 그린 영역이 실제로 지우는 자리(Redactor)와 맞는다.
        if (UprightImage.Load(path) is not BitmapSource bitmap)
        {
            PageImage.Source = null;
            Hint.Text = "이미지를 열 수 없습니다. 다른 기준 이미지를 고르세요.";
            Hint.Visibility = Visibility.Visible;
            ApplyScale();
            return;
        }
        PageImage.Source = bitmap;
        // 이미지 DPI와 상관없이 픽셀 크기로 그린다. 입력·표시 캔버스와 좌표계를 맞춘다.
        PageImage.Width = bitmap.PixelWidth;
        PageImage.Height = bitmap.PixelHeight;
        Surface.Width = bitmap.PixelWidth;
        Surface.Height = bitmap.PixelHeight;
        Input.Width = Overlay.Width = bitmap.PixelWidth;
        Input.Height = Overlay.Height = bitmap.PixelHeight;
        Hint.Visibility = Visibility.Collapsed;
        ApplyScale();
    }

    private void Redraw()
    {
        Overlay.Children.Clear();
        if (_vm is null || PageImage.Source is not BitmapSource image) return;
        var questions = Mode == RegionEditorMode.Questions;
        foreach (var region in _vm.Regions.Where(r => r.PageIndex == _vm.CurrentPageIndex))
        {
            var color = region.Kind == RegionKind.Privacy ? Colors.Firebrick : Colors.SeaGreen;
            if (questions) color = Color.FromArgb(110, color.R, color.G, color.B);
            var rect = new Rectangle
            {
                Width = region.Rect.Width * image.PixelWidth,
                Height = region.Rect.Height * image.PixelHeight,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 4,
                Fill = new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B)),
            };
            Canvas.SetLeft(rect, region.Rect.X * image.PixelWidth);
            Canvas.SetTop(rect, region.Rect.Y * image.PixelHeight);
            Overlay.Children.Add(rect);

            var label = new TextBlock { Text = region.KindLabel, Foreground = Brushes.White, Background = new SolidColorBrush(color), FontSize = 28, Padding = new Thickness(4, 0, 4, 0) };
            Canvas.SetLeft(label, region.Rect.X * image.PixelWidth);
            Canvas.SetTop(label, Math.Max(0, region.Rect.Y * image.PixelHeight - 38));
            Overlay.Children.Add(label);
        }
        if (!questions) return;
        var blue = Color.FromRgb(0x25, 0x63, 0xEB);
        foreach (var q in _vm.Questions.Where(q => q.Area?.PageIndex == _vm.CurrentPageIndex))
        {
            var r = q.Area!.Rect;
            var rect = new Rectangle
            {
                Width = r.Width * image.PixelWidth,
                Height = r.Height * image.PixelHeight,
                Stroke = new SolidColorBrush(blue),
                StrokeThickness = 4,
                Fill = new SolidColorBrush(Color.FromArgb(30, blue.R, blue.G, blue.B)),
            };
            Canvas.SetLeft(rect, r.X * image.PixelWidth);
            Canvas.SetTop(rect, r.Y * image.PixelHeight);
            Overlay.Children.Add(rect);

            var label = new TextBlock { Text = q.Label, Foreground = Brushes.White, Background = new SolidColorBrush(blue), FontSize = 28, Padding = new Thickness(4, 0, 4, 0) };
            Canvas.SetLeft(label, r.X * image.PixelWidth);
            Canvas.SetTop(label, Math.Max(0, r.Y * image.PixelHeight - 38));
            Overlay.Children.Add(label);
        }
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (PageImage.Source is null) return;
        _start = e.GetPosition(Input);
        Input.CaptureMouse();
        Rubber.Visibility = Visibility.Visible;
        Update(_start.Value);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_start is not null) Update(e.GetPosition(Input));
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_start is not Point start || PageImage.Source is not BitmapSource image) return;
        var end = e.GetPosition(Input);
        Input.ReleaseMouseCapture();
        Rubber.Visibility = Visibility.Collapsed;
        _start = null;
        if (Mode == RegionEditorMode.Questions)
            _vm?.AddQuestionFromPixels(start.X, start.Y, end.X - start.X, end.Y - start.Y, image.PixelWidth, image.PixelHeight);
        else
            _vm?.AddRegionFromPixels(start.X, start.Y, end.X - start.X, end.Y - start.Y, image.PixelWidth, image.PixelHeight);
    }

    private void Update(Point current)
    {
        if (_start is not Point start) return;
        Canvas.SetLeft(Rubber, Math.Min(start.X, current.X));
        Canvas.SetTop(Rubber, Math.Min(start.Y, current.Y));
        Rubber.Width = Math.Abs(current.X - start.X);
        Rubber.Height = Math.Abs(current.Y - start.Y);
    }
}
