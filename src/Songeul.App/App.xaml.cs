using System.Windows;
using Songeul.App.Services;
using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Infrastructure.Storage;

namespace Songeul.App;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // 한 사용자 PC에서 앱은 하나만 실행한다(두 창이 같은 쪽을 동시에 보내거나 복구가 서로를 방해하지 않게).
        // 예전 이름의 앱과 같은 자료를 동시에 쓰지 않게 잠금 이름은 그대로 둔다.
        _single = new Mutex(true, @"Local\OcrMasterpiece.v2", out var first);
        if (!first)
        {
            MessageBox.Show("손글이 이미 실행 중입니다. 열려 있는 창을 사용하세요.", "손글", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        // SONGEUL_DATA_DIR(예전 이름 OCRM_DATA_DIR)가 있으면 DB·작업 폴더·비밀값을 그 아래에 둔다(시험·휴대용 실행).
        var dataDir = Environment.GetEnvironmentVariable("SONGEUL_DATA_DIR") is { Length: > 0 } dir ? dir : Environment.GetEnvironmentVariable("OCRM_DATA_DIR");
        var dbPath = dataDir is { Length: > 0 } ? System.IO.Path.Combine(dataDir, "app.db") : Database.DefaultPath;
        var workRoot = dataDir is { Length: > 0 } ? System.IO.Path.Combine(dataDir, "work") : AssignmentFolders.DefaultWorkRoot;
        string? secrets = dataDir is { Length: > 0 } ? System.IO.Path.Combine(dataDir, "secrets") : null;
        var db = new Database(dbPath);
        db.Migrate();
        // 앱이 OCR 응답을 기다리다 꺼졌으면 그 쪽은 결과 미확인, 실행은 일시정지로 둔다.
        new OcrRepository(db).RecoverInterrupted();
        // 파일 정리 중에 꺼졌으면 남은 이동만 마무리한다.
        new FileArchiver(db).Recover();
        // 지난 실행이 갑자기 꺼져 임시 폴더에 남은 작업 자료(제거 전 쪽 그림 등)를 지운다.
        Infrastructure.Ocr.Engines.ScratchFolder.PurgeLeftovers();
        ReconcileArchives(db, workRoot);
        var main = MainViewModel.Create(db, new FileDialogService(), workRoot, secrets);
        new MainWindow { DataContext = main }.Show();
    }

    /// <summary>연결은 바뀌었는데 파일 정리 전에 꺼진 경우를 위해, 시작할 때 모든 과제의 보관 위치를 맞춘다.</summary>
    private static void ReconcileArchives(Database db, string workRoot)
    {
        try
        {
            var assignments = new AssignmentRepository(db);
            var roster = new RosterRepository(db);
            var overview = new SubmissionOverview(assignments, new LinkRepository(db), new OcrRepository(db), roster, new ReviewRepository(db));
            var archiver = new FileArchiver(db);
            foreach (var term in roster.ListTerms())
                foreach (var a in assignments.List(term))
                    archiver.Execute(SubmissionOverview.PlanArchive(a, AssignmentFolders.For(workRoot, a), overview.Load(a)));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // 화면의 '파일 정리'로 다시 할 수 있다.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_single is not null)
        {
            try { _single.ReleaseMutex(); } catch (ApplicationException) { }
            _single.Dispose();
        }
        base.OnExit(e);
    }
}
