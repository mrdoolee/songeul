using System.Collections;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.App.ViewModels;
using Songeul.Core.Assignments;

namespace Songeul.App.Views;

/// <summary>
/// 스캔 한 쪽의 작은 미리보기 위에 그린 영역을 겹쳐 보인다. Redacted면 개인정보 영역을
/// 실제 제거본처럼 흰색으로 지운 모습으로 보인다. 영역 목록이 바뀌면 바로 다시 그린다.
/// </summary>
public sealed class RegionPreview : FrameworkElement
{
    public static readonly DependencyProperty ImagePathProperty =
        DependencyProperty.Register(nameof(ImagePath), typeof(string), typeof(RegionPreview),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((RegionPreview)d).LoadImage()));
    public static readonly DependencyProperty RegionsProperty =
        DependencyProperty.Register(nameof(Regions), typeof(IEnumerable), typeof(RegionPreview),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnRegionsChanged));
    public static readonly DependencyProperty PageIndexProperty =
        DependencyProperty.Register(nameof(PageIndex), typeof(int), typeof(RegionPreview),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty QuestionsProperty =
        DependencyProperty.Register(nameof(Questions), typeof(IEnumerable), typeof(RegionPreview),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnRegionsChanged));
    public static readonly DependencyProperty RedactedProperty =
        DependencyProperty.Register(nameof(Redacted), typeof(bool), typeof(RegionPreview),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public string? ImagePath { get => (string?)GetValue(ImagePathProperty); set => SetValue(ImagePathProperty, value); }
    public IEnumerable? Regions { get => (IEnumerable?)GetValue(RegionsProperty); set => SetValue(RegionsProperty, value); }
    public int PageIndex { get => (int)GetValue(PageIndexProperty); set => SetValue(PageIndexProperty, value); }
    public bool Redacted { get => (bool)GetValue(RedactedProperty); set => SetValue(RedactedProperty, value); }

    /// <summary>자리를 정한 문항(QuestionItem). 주면 파란 상자와 문항 이름을 함께 그린다.</summary>
    public IEnumerable? Questions { get => (IEnumerable?)GetValue(QuestionsProperty); set => SetValue(QuestionsProperty, value); }

    /// <summary>미리보기로 줄여 읽을 너비(픽셀).</summary>
    public int DecodeWidth { get; set; } = 360;

    private BitmapSource? _bitmap;
    private INotifyCollectionChanged? _watched;
    private INotifyCollectionChanged? _watchedQuestions;
    private readonly List<System.ComponentModel.INotifyPropertyChanged> _watchedItems = [];
    private static readonly Brush QuestionStroke = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly Brush QuestionFill = Freeze(new SolidColorBrush(Color.FromArgb(30, 0x25, 0x63, 0xEB)));

    private static readonly Brush PrivacyStroke = Freeze(new SolidColorBrush(Colors.Firebrick));
    private static readonly Brush PrivacyFill = Freeze(new SolidColorBrush(Color.FromArgb(60, 178, 34, 34)));
    private static readonly Brush IdStroke = Freeze(new SolidColorBrush(Colors.SeaGreen));
    private static readonly Brush IdFill = Freeze(new SolidColorBrush(Color.FromArgb(40, 46, 139, 87)));
    private static readonly Pen RedactedEdge = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)), 1) { DashStyle = DashStyles.Dash });

    public RegionPreview()
    {
        Loaded += (_, _) => Watch(Regions);
        Unloaded += (_, _) => Watch(null);
        Loaded += (_, _) => WatchQuestions(Questions);
        Unloaded += (_, _) => WatchQuestions(null);
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    private static void OnRegionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var p = (RegionPreview)d;
        if (!p.IsLoaded) return;
        if (e.Property == QuestionsProperty) p.WatchQuestions(e.NewValue as IEnumerable);
        else p.Watch(e.NewValue as IEnumerable);
    }

    /// <summary>문항 목록과 문항마다의 이름·자리 변경을 따라 다시 그린다.</summary>
    private void WatchQuestions(IEnumerable? questions)
    {
        if (_watchedQuestions is not null) _watchedQuestions.CollectionChanged -= OnQuestionsChanged;
        foreach (var item in _watchedItems) item.PropertyChanged -= OnItemChanged;
        _watchedItems.Clear();
        _watchedQuestions = questions as INotifyCollectionChanged;
        if (_watchedQuestions is not null) _watchedQuestions.CollectionChanged += OnQuestionsChanged;
        if (questions is not null)
        {
            _watchedItems.AddRange(questions.OfType<System.ComponentModel.INotifyPropertyChanged>());
            foreach (var item in _watchedItems) item.PropertyChanged += OnItemChanged;
        }
        InvalidateVisual();
    }

    private void OnQuestionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => WatchQuestions(Questions);

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => InvalidateVisual();

    private void Watch(IEnumerable? regions)
    {
        if (_watched is not null) _watched.CollectionChanged -= OnCollectionChanged;
        _watched = regions as INotifyCollectionChanged;
        if (_watched is not null) _watched.CollectionChanged += OnCollectionChanged;
        InvalidateVisual();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    private void LoadImage()
    {
        _bitmap = null;
        // EXIF 방향대로 세워야 겹쳐 보이는 영역이 실제 제거본과 같은 자리다.
        _bitmap = UprightImage.Load(ImagePath, DecodeWidth);
    }

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsInfinity(availableSize.Width) ? 180 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 240 : availableSize.Height);

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Brushes.White, null, bounds);
        if (_bitmap is null || ActualWidth < 1 || ActualHeight < 1) return;

        // 쪽 비율을 지키며 가운데에 맞춘다(Uniform).
        var scale = Math.Min(ActualWidth / _bitmap.PixelWidth, ActualHeight / _bitmap.PixelHeight);
        var w = _bitmap.PixelWidth * scale;
        var h = _bitmap.PixelHeight * scale;
        var page = new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
        dc.DrawImage(_bitmap, page);

        foreach (var region in (Regions ?? Array.Empty<object>()).OfType<RegionItem>().Where(r => r.PageIndex == PageIndex))
        {
            var r = new Rect(page.X + region.Rect.X * page.Width, page.Y + region.Rect.Y * page.Height,
                region.Rect.Width * page.Width, region.Rect.Height * page.Height);
            if (region.Kind == RegionKind.Privacy)
            {
                if (Redacted) dc.DrawRectangle(Brushes.White, RedactedEdge, r);
                else dc.DrawRectangle(PrivacyFill, new Pen(PrivacyStroke, 1.5), r);
            }
            else if (!Redacted)
            {
                dc.DrawRectangle(IdFill, new Pen(IdStroke, 1.5), r);
            }
        }

        if (Questions is null) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var q in Questions.OfType<QuestionItem>().Where(q => q.Area?.PageIndex == PageIndex))
        {
            var a = q.Area!.Rect;
            var r = new Rect(page.X + a.X * page.Width, page.Y + a.Y * page.Height, a.Width * page.Width, a.Height * page.Height);
            dc.DrawRectangle(QuestionFill, new Pen(QuestionStroke, 2), r);
            var text = new FormattedText(q.Label, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Malgun Gothic"), 12, Brushes.White, dpi) { MaxTextWidth = Math.Max(20, r.Width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            var tag = new Rect(r.X, Math.Max(page.Y, r.Y - text.Height - 2), Math.Min(r.Width, text.Width + 8), text.Height + 2);
            dc.DrawRectangle(QuestionStroke, null, tag);
            dc.DrawText(text, new Point(tag.X + 4, tag.Y + 1));
        }
    }
}
