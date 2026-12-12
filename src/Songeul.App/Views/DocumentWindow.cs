using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Songeul.App.Views;

/// <summary>앱 문서(사용 설명서·제작자 안내·오픈소스 고지)를 보여 주는 창. 작업하면서 볼 수 있게 모달이 아니다.</summary>
public sealed class DocumentWindow : Window
{
    private readonly FlowDocumentScrollViewer _viewer;

    public DocumentWindow(string title, string subtitle, string markdown, double width = 860, double height = 880)
    {
        Title = title;
        Width = width;
        Height = height;
        MinWidth = 480;
        MinHeight = 360;
        FontFamily = new FontFamily("Malgun Gothic");
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (Application.Current?.TryFindResource("Canvas") is Brush canvas) Background = canvas;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };

        var header = new Border
        {
            Background = Brushes.White,
            BorderBrush = Application.Current?.TryFindResource("Line") as Brush ?? Brushes.LightGray,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(28, 14, 28, 14),
        };
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Application.Current?.TryFindResource("Ink") as Brush ?? Brushes.Black });
        heading.Children.Add(new TextBlock { Text = subtitle, FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), Foreground = Application.Current?.TryFindResource("Ink3") as Brush ?? Brushes.Gray, TextWrapping = TextWrapping.Wrap });
        header.Child = heading;

        _viewer = new FlowDocumentScrollViewer
        {
            Document = MarkdownDocument.Build(markdown),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsToolBarVisible = false,
            Focusable = true,
        };
        var card = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(14),
            BorderBrush = header.BorderBrush,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(20, 16, 20, 20),
            Padding = new Thickness(2),
            Child = _viewer,
        };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(card);
        Content = root;
        // 열자마자 PageDown·화살표로 문서를 넘길 수 있게 문서에 포커스를 둔다.
        Loaded += (_, _) => _viewer.Focus();
    }

    /// <summary>창 크기를 소유자 창이 있는 모니터의 작업 영역 안으로 줄인다(작업 표시줄에 가리지 않게).</summary>
    public void FitTo(Window owner)
    {
        var work = WorkArea(owner);
        Width = Math.Min(Width, Math.Max(MinWidth, work.Width - 32));
        Height = Math.Min(Height, Math.Max(MinHeight, work.Height - 32));
    }

    private static Rect WorkArea(Window owner)
    {
        var handle = new WindowInteropHelper(owner).Handle;
        var monitor = handle == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return SystemParameters.WorkArea;
        var r = info.Work;
        var device = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        // 장치 픽셀을 WPF 단위(DIP)로 바꾼다(배율 125%·150% 화면).
        var toDip = PresentationSource.FromVisual(owner)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return Rect.Transform(device, toDip);
    }

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>보여 주는 문서(테스트용).</summary>
    public System.Windows.Documents.FlowDocument Document => _viewer.Document;
}
