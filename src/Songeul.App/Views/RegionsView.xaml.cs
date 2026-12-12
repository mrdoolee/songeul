using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Songeul.App.ViewModels;

namespace Songeul.App.Views;

/// <summary>가져온 스캔 위에 식별 칸·개인정보 영역을 그리고 모든 제출 건에 맞는지 확인하는 화면(문항도 여기서 정한다).</summary>
public partial class RegionsView : UserControl
{
    private AssignmentsViewModel? _vm;
    private bool _reloading;

    public RegionsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.Questions.CollectionChanged -= OnQuestionsChanged;
            _vm = DataContext as AssignmentsViewModel;
            if (_vm is not null) _vm.Questions.CollectionChanged += OnQuestionsChanged;
        };
    }

    /// <summary>
    /// 문항을 하나 더하면 오른쪽 목록 끝(새 문항)을 보인다. 과제를 바꿔 문항을 통째로 다시 채울 때는 맨 위로 돌린다.
    /// </summary>
    private void OnQuestionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            // 다시 채우기는 Clear 직후 같은 호출 안에서 끝난다. Send 순위로 풀어 그 뒤 사용자가 더한 문항은 놓치지 않는다.
            _reloading = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Send, () => _reloading = false);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => QuestionScroll.ScrollToTop());
        }
        else if (e.Action == NotifyCollectionChangedAction.Add && !_reloading)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => QuestionScroll.ScrollToEnd());
    }

    /// <summary>맞춤 확인 칸 하나의 너비(미리보기 190 + 테두리·여백).</summary>
    private const double OverlayCellWidth = 214;

    /// <summary>화면 너비에 들어가는 만큼만 한 줄에 놓는다(가로로 잘리지 않게).</summary>
    private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (DataContext is not AssignmentsViewModel vm || e.NewSize.Width < 1) return;
        var columns = Math.Max(1, (int)((e.NewSize.Width - 24) / OverlayCellWidth));
        if (vm.OverlayColumns != columns) vm.OverlayColumns = columns;
    }

    /// <summary>맞춤 확인에서 고른 쪽을 기준 이미지로 열고 ‘영역 그리기’로 돌아간다.</summary>
    private void OnOverlayClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OverlayItem item } || DataContext is not AssignmentsViewModel vm) return;
        vm.UseAsReferenceCommand.Execute(item);
        Nav.GoTo("1");
    }
}
