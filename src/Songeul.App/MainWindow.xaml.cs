using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Songeul.App.ViewModels;
using Songeul.App.Views;

namespace Songeul.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // 화면 마지막 단계의 ‘다음 단계’, 첫 단계의 ‘이전 단계’ 버튼.
        CommandBindings.Add(new CommandBinding(StepNav.NextScreenCommand, (_, _) => (DataContext as MainViewModel)?.GoNextCommand.Execute(null)));
        CommandBindings.Add(new CommandBinding(StepNav.PreviousScreenCommand, (_, _) => (DataContext as MainViewModel)?.GoPreviousCommand.Execute(null)));
        _toastTimer = new DispatcherTimer { Interval = ToastShown };
        _toastTimer.Tick += (_, _) => HideToastUnlessWorking();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.PropertyChanged -= OnMainChanged;
            if (e.NewValue is MainViewModel main) main.PropertyChanged += OnMainChanged;
        };
    }

    /// <summary>알림이 떠 있는 시간(작업 중이면 끝날 때까지 더 둔다).</summary>
    private static readonly TimeSpan ToastShown = TimeSpan.FromSeconds(5);

    private readonly DispatcherTimer _toastTimer;

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel main) return;
        if (e.PropertyName == nameof(MainViewModel.StatusMessage) && !string.IsNullOrWhiteSpace(main.StatusMessage)) ShowToast();
        if (e.PropertyName == nameof(MainViewModel.IsWorking))
        {
            if (main.IsWorking) ShowToast();
            else if (string.IsNullOrWhiteSpace(main.StatusMessage)) HideToastNow();   // 알릴 글 없이 끝났으면 빈 알림을 남기지 않는다
            else RestartToastTimer();
        }
    }

    private void HideToastNow()
    {
        _toastTimer.Stop();
        Toast.BeginAnimation(OpacityProperty, null);
        Toast.Opacity = 0;
        Toast.Visibility = Visibility.Collapsed;
    }

    /// <summary>알림을 띄우고(이미 떠 있으면 그대로) 사라질 시간을 다시 잰다.</summary>
    private void ShowToast()
    {
        if (DataContext is MainViewModel { StatusMessage: null or "" , IsWorking: false }) return;
        if (Toast.Visibility != Visibility.Visible)
        {
            Toast.Visibility = Visibility.Visible;
            Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        }
        else
        {
            Toast.BeginAnimation(OpacityProperty, null);
            Toast.Opacity = 1;
        }
        RestartToastTimer();
    }

    private void RestartToastTimer()
    {
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToastUnlessWorking()
    {
        _toastTimer.Stop();
        if (DataContext is MainViewModel { IsWorking: true }) return;   // 작업이 끝나면 IsWorking 알림이 다시 잰다
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) =>
        {
            if (Toast.Opacity != 0) return;
            Toast.Visibility = Visibility.Collapsed;
            (DataContext as MainViewModel)?.ClearStatusMessages();
        };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    // ---- 사용 설명서 · 제작자 안내 · 오픈소스 고지 (같은 창이 열려 있으면 앞으로 가져온다) ----

    private readonly Dictionary<string, DocumentWindow> _docs = [];

    /// <summary>문서 창을 연다(이미 열려 있으면 앞으로). 테스트가 열린 창을 확인할 수 있게 돌려준다.</summary>
    public DocumentWindow OpenDocument(string key, Func<DocumentWindow> create)
    {
        if (_docs.TryGetValue(key, out var open))
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return open;
        }
        var window = create();
        window.Owner = this;
        window.ShowActivated = ShowActivated;
        window.FitTo(this);
        window.Closed += (_, _) => _docs.Remove(key);
        _docs[key] = window;
        window.Show();
        return window;
    }

    private void OnOpenGuide(object sender, RoutedEventArgs e)
        => OpenDocument("guide", () => new DocumentWindow("사용 설명서", "단계별로 할 일과 외부 OCR 준비, 데이터 위치를 안내합니다. Esc로 닫습니다.", AppDocs.Guide));

    private void OnOpenVideo(object sender, RoutedEventArgs e)
        => MarkdownDocument.OpenInBrowser(new Uri(AppDocs.ManualVideoUrl));

    private void OnOpenCredit(object sender, RoutedEventArgs e)
        => OpenDocument("credit", () => new DocumentWindow("제작자 안내", "손글 " + AppDocs.VersionText, AppDocs.Credit, 580, 600));

    private void OnOpenPrivacy(object sender, RoutedEventArgs e)
        => OpenDocument("privacy", () => new DocumentWindow("개인정보 처리방침", "손글이 다루는 개인정보와 처리 방법", AppDocs.Privacy));

    private void OnOpenNotices(object sender, RoutedEventArgs e)
        => OpenDocument("notices", () => new DocumentWindow("오픈소스 고지", "설치본에 포함되거나 실행 중에 쓰는 구성 요소와 라이선스", AppDocs.Notices, 860, 620));

    protected override void OnClosing(CancelEventArgs e)
    {
        // 저장하지 않은 과제·영역 입력을 묻고(머물기면 닫지 않는다), 학생 연결 뒤 미뤄 둔 파일 정리를 닫기 전에 마친다.
        if (DataContext is MainViewModel main && !main.PrepareToClose())
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }
}
