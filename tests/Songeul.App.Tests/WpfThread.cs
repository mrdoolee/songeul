using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace Songeul.App.Tests;

/// <summary>
/// 창을 띄우는 테스트가 함께 쓰는 STA 스레드 하나. WPF Application은 프로세스에 하나뿐이고 만든 스레드에 묶이므로,
/// 앱 리소스(테마)를 쓰는 창 테스트는 모두 이 스레드에서 돌린다.
/// </summary>
internal static class WpfThread
{
    private static readonly Lazy<Dispatcher> Ui = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "WPF tests" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    /// <summary>앱(테마 리소스)을 한 번 만든 뒤 그 스레드에서 action을 돌린다. 실패하면 그 예외를 그대로 던진다.</summary>
    public static void Run(Action action)
    {
        Exception? failure = null;
        Ui.Value.Invoke(() =>
        {
            try
            {
                if (Application.Current is null)
                {
                    // 실제 App은 시작할 때 기본 데이터 폴더의 DB를 열고 복구를 돌리므로 쓰지 않는다.
                    // 빈 Application에 화면 테마만 넣는다. 창을 닫아도 끝나지 않게 한다(프로세스에 한 번만 만들 수 있다).
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/Songeul;component/Themes/Theme.xaml", UriKind.Absolute),
                    });
                }
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>쌓인 화면 일(로드·바인딩·배치)을 끝낼 때까지 돌린다.</summary>
    public static void Pump(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }
}
