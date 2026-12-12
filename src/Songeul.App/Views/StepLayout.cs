using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Songeul.App.Views;

/// <summary>
/// 한 화면 안의 진행 단계 한 쪽: 번호·제목·설명 머리와 내용, 아래에 이전·다음 버튼.
/// 위 단계 바(StepNav)가 한 번에 한 단계만 보이게 넘긴다. 끝난 단계(IsDone)는 번호 대신 초록 체크가 보인다.
/// </summary>
public class StepSection : ContentControl
{
    public static readonly DependencyProperty NumberProperty =
        DependencyProperty.Register(nameof(Number), typeof(string), typeof(StepSection), new PropertyMetadata(""));
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(StepSection), new PropertyMetadata(""));
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(StepSection), new PropertyMetadata(null));
    public static readonly DependencyProperty IsDoneProperty =
        DependencyProperty.Register(nameof(IsDone), typeof(bool), typeof(StepSection), new PropertyMetadata(false));
    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(StepSection), new PropertyMetadata(false));
    public static readonly DependencyProperty IsHiddenPageProperty =
        DependencyProperty.Register(nameof(IsHiddenPage), typeof(bool), typeof(StepSection), new PropertyMetadata(false));
    public static readonly DependencyProperty IsPagedProperty =
        DependencyProperty.Register(nameof(IsPaged), typeof(bool), typeof(StepSection), new PropertyMetadata(false));
    public static readonly DependencyProperty PreviousSectionProperty =
        DependencyProperty.Register(nameof(PreviousSection), typeof(StepSection), typeof(StepSection), new PropertyMetadata(null));
    public static readonly DependencyProperty NextSectionProperty =
        DependencyProperty.Register(nameof(NextSection), typeof(StepSection), typeof(StepSection), new PropertyMetadata(null));
    public static readonly DependencyProperty HeaderContentProperty =
        DependencyProperty.Register(nameof(HeaderContent), typeof(object), typeof(StepSection), new PropertyMetadata(null));

    public string Number { get => (string)GetValue(NumberProperty); set => SetValue(NumberProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Description { get => (string?)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public bool IsDone { get => (bool)GetValue(IsDoneProperty); set => SetValue(IsDoneProperty, value); }

    /// <summary>위 단계 바에서 지금 펼친 단계.</summary>
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    /// <summary>다른 단계를 보고 있어서 접어 둔 단계.</summary>
    public bool IsHiddenPage { get => (bool)GetValue(IsHiddenPageProperty); set => SetValue(IsHiddenPageProperty, value); }

    /// <summary>단계 바가 넘기는 단계(아래 이전·다음 버튼을 보인다).</summary>
    public bool IsPaged { get => (bool)GetValue(IsPagedProperty); set => SetValue(IsPagedProperty, value); }

    /// <summary>이 화면의 앞 단계. 첫 단계면 null(이전 화면으로 간다).</summary>
    public StepSection? PreviousSection { get => (StepSection?)GetValue(PreviousSectionProperty); set => SetValue(PreviousSectionProperty, value); }

    /// <summary>이 화면의 다음 단계. 마지막 단계면 null(다음 화면으로 간다).</summary>
    public StepSection? NextSection { get => (StepSection?)GetValue(NextSectionProperty); set => SetValue(NextSectionProperty, value); }

    /// <summary>제목 오른쪽에 둘 요소(상태 칩·작은 버튼 등).</summary>
    public object? HeaderContent { get => GetValue(HeaderContentProperty); set => SetValue(HeaderContentProperty, value); }
}

/// <summary>
/// 화면 위에 고정되는 단계 바. 대상 ScrollViewer 안의 StepSection을 차례대로 보여 주고,
/// 한 번에 한 단계만 펼친다. 누르거나 단계 아래 ‘다음’을 누르면 그 단계로 넘어간다.
/// </summary>
public class StepNav : Control
{
    /// <summary>이 화면의 한 단계로 간다(매개변수: StepSection).</summary>
    public static readonly RoutedCommand GoCommand = new(nameof(GoCommand), typeof(StepNav));

    /// <summary>화면의 마지막 단계에서 다음 화면으로 간다. 창이 처리한다.</summary>
    public static readonly RoutedCommand NextScreenCommand = new(nameof(NextScreenCommand), typeof(StepNav));

    /// <summary>화면의 첫 단계에서 이전 화면으로 간다. 창이 처리한다.</summary>
    public static readonly RoutedCommand PreviousScreenCommand = new(nameof(PreviousScreenCommand), typeof(StepNav));

    /// <summary>다음 화면 이름(예: ‘3단계 스캔 가져오기’). 창에서 정하면 화면 안 단계까지 물려 내려간다.</summary>
    public static readonly DependencyProperty NextScreenTitleProperty =
        DependencyProperty.RegisterAttached("NextScreenTitle", typeof(string), typeof(StepNav),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>이전 화면 이름.</summary>
    public static readonly DependencyProperty PreviousScreenTitleProperty =
        DependencyProperty.RegisterAttached("PreviousScreenTitle", typeof(string), typeof(StepNav),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static string? GetNextScreenTitle(DependencyObject d) => (string?)d.GetValue(NextScreenTitleProperty);
    public static void SetNextScreenTitle(DependencyObject d, string? value) => d.SetValue(NextScreenTitleProperty, value);
    public static string? GetPreviousScreenTitle(DependencyObject d) => (string?)d.GetValue(PreviousScreenTitleProperty);
    public static void SetPreviousScreenTitle(DependencyObject d, string? value) => d.SetValue(PreviousScreenTitleProperty, value);

    public static readonly DependencyProperty TargetProperty =
        DependencyProperty.Register(nameof(Target), typeof(ScrollViewer), typeof(StepNav), new PropertyMetadata(null, OnTargetChanged));

    public ScrollViewer? Target { get => (ScrollViewer?)GetValue(TargetProperty); set => SetValue(TargetProperty, value); }

    /// <summary>
    /// 단계 바 항목. 카드(UIElement)를 그대로 ItemsSource에 넣으면 ItemsControl이 카드를 바 안으로 옮겨 버리므로 감싸서 넣는다.
    /// </summary>
    public ObservableCollection<StepNavEntry> Sections { get; } = [];

    /// <summary>지금 펼친 단계.</summary>
    public StepSection? Current { get; private set; }

    /// <summary>펼친 단계가 바뀌었다.</summary>
    public event Action<StepSection?>? CurrentChanged;

    private readonly CommandBinding _goBinding;
    private static readonly DependencyPropertyDescriptor VisibilityDescriptor =
        DependencyPropertyDescriptor.FromProperty(VisibilityProperty, typeof(StepSection));

    public StepNav()
    {
        _goBinding = new CommandBinding(GoCommand, (_, e) =>
        {
            if (e.Parameter is StepSection s) GoTo(s);
            e.Handled = true;
        });
        CommandBindings.Add(_goBinding);
    }

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var nav = (StepNav)d;
        if (e.OldValue is ScrollViewer old)
        {
            old.Loaded -= nav.OnTargetLoaded;
            old.Unloaded -= nav.OnTargetUnloaded;
            old.CommandBindings.Remove(nav._goBinding);
            nav.Release();
        }
        if (e.NewValue is ScrollViewer target)
        {
            target.Loaded += nav.OnTargetLoaded;
            target.Unloaded += nav.OnTargetUnloaded;
            // 단계 아래 이전·다음 버튼은 대상 안에 있으므로 대상에서도 받는다.
            target.CommandBindings.Add(nav._goBinding);
            nav.Collect();
        }
    }

    private void OnTargetLoaded(object sender, RoutedEventArgs e) => Collect();

    /// <summary>화면이 내려가면 단계 표시 변경 구독을 푼다(정적 속성 추적기가 화면을 붙잡지 않게). 펼친 단계는 기억한다.</summary>
    private void OnTargetUnloaded(object sender, RoutedEventArgs e) => Release();

    private void Release()
    {
        foreach (var e in Sections) VisibilityDescriptor.RemoveValueChanged(e.Section, OnSectionVisibilityChanged);
        Sections.Clear();
    }

    /// <summary>대상 안의 단계 카드를 화면 순서대로 모은다.</summary>
    public void Collect()
    {
        var found = Target?.Content is DependencyObject root ? Find(root).ToList() : [];
        if (found.SequenceEqual(Sections.Select(e => e.Section))) return;
        Release();
        foreach (var s in found)
        {
            Sections.Add(new StepNavEntry(s));
            s.IsPaged = true;
            VisibilityDescriptor.AddValueChanged(s, OnSectionVisibilityChanged);
        }
        if (Current is not null && !found.Contains(Current)) Current = null;
        UpdatePages();
    }

    private void OnSectionVisibilityChanged(object? sender, EventArgs e) => UpdatePages();

    private static IEnumerable<StepSection> Find(DependencyObject root)
    {
        // 단계 카드 안에 다시 단계 카드를 두지 않으므로 찾은 카드 안쪽은 보지 않는다.
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is StepSection s) yield return s;
            else foreach (var nested in Find(child)) yield return nested;
        }
    }

    /// <summary>숨기지 않은(조건에 맞는) 단계만, 화면 순서대로.</summary>
    private List<StepSection> Pages() => Sections.Select(e => e.Section).Where(s => s.Visibility == Visibility.Visible).ToList();

    /// <summary>그 단계를 펼치고 맨 위로 올린다.</summary>
    public void GoTo(StepSection section)
    {
        if (!Sections.Any(e => ReferenceEquals(e.Section, section)) || section.Visibility != Visibility.Visible) return;
        if (ReferenceEquals(Current, section)) return;
        var before = Current;
        Current = section;
        UpdatePages(before);
    }

    /// <summary>번호로 단계를 펼친다(화면 코드에서 다른 단계로 보낼 때).</summary>
    public void GoTo(string number)
    {
        if (Sections.Select(e => e.Section).FirstOrDefault(s => s.Number == number) is StepSection s) GoTo(s);
    }

    private void UpdatePages() => UpdatePages(Current);

    /// <summary>펼칠 단계를 정하고 앞뒤 단계를 잇는다. 펼친 단계가 바뀌면(숨겨져 옮겨 간 때도) 맨 위로 올린다.</summary>
    private void UpdatePages(StepSection? before)
    {
        var all = Sections.Select(e => e.Section).ToList();
        var pages = Pages();
        if (Current is null || !pages.Contains(Current))
        {
            // 보던 단계가 숨겨지면 그 뒤 단계, 없으면 앞 단계로 간다.
            var at = Current is null ? 0 : all.IndexOf(Current);
            Current = pages.FirstOrDefault(s => all.IndexOf(s) >= at) ?? pages.LastOrDefault();
        }
        for (var i = 0; i < all.Count; i++)
        {
            var s = all[i];
            var page = pages.IndexOf(s);
            s.IsActive = ReferenceEquals(s, Current);
            s.IsHiddenPage = !s.IsActive;
            s.PreviousSection = page > 0 ? pages[page - 1] : null;
            s.NextSection = page >= 0 && page < pages.Count - 1 ? pages[page + 1] : null;
        }
        if (!ReferenceEquals(before, Current))
        {
            Target?.ScrollToTop();
            CurrentChanged?.Invoke(Current);
        }
    }
}

/// <summary>단계 바의 한 칸: 가리키는 단계 카드.</summary>
public sealed record StepNavEntry(StepSection Section);

/// <summary>ScrollViewer 안에 놓인 목록·표가 끝까지 스크롤되면 휠을 바깥 화면으로 넘긴다.</summary>
public static class WheelBubbling
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(WheelBubbling), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        if ((bool)e.NewValue) element.PreviewMouseWheel += OnWheel;
        else element.PreviewMouseWheel -= OnWheel;
    }

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject d || e.Handled) return;
        var inner = FindScroll(d);
        var atTop = inner is null || inner.VerticalOffset <= 0;
        var atBottom = inner is null || inner.VerticalOffset >= inner.ScrollableHeight - 0.5;
        if (inner is not null && inner.ScrollableHeight > 0 && !(e.Delta > 0 && atTop) && !(e.Delta < 0 && atBottom)) return;
        e.Handled = true;
        var parent = VisualTreeHelper.GetParent(d) as UIElement;
        parent?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender });
    }

    private static ScrollViewer? FindScroll(DependencyObject d)
    {
        if (d is ScrollViewer s) return s;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScroll(VisualTreeHelper.GetChild(d, i)) is ScrollViewer found) return found;
        return null;
    }
}
