using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Recognition;

namespace Songeul.App.Tests;

/// <summary>합성 학습지로 명단 → 과제 → 스캔 → PC 안 인식 → 자동 연결까지 이어지는지 본다. 결과 화면을 %TEMP%\songeul-render\linking.png로 그린다.</summary>
[Collection("Wpf")]
public sealed class EndToEndLinkingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-e2e-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Synthetic_worksheets_link_through_real_recognizer()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        var term = new Term(2026, 1);
        var roster = new RosterRepository(db);
        roster.AddTerm(term);
        IncomingRosterRow Row(string sn, string name, int n) => new(new ValidRosterRow(2, sn, name, 2, 2, n, null, false), "2-2");
        roster.Apply(term, RosterDiff.Compute([], [Row("2201", "가상하나", 1), Row("2202", "가상두리", 2), Row("2203", "가상세찌", 3)]), RosterApplyOptions.None);

        var work = Path.Combine(_dir, "work");
        var main = MainViewModel.Create(db, new FakeDialogs(), work);
        NormalizedRect classBox = new(0.62, 0.12, 0.3, 0.04), numberBox = new(0.62, 0.17, 0.3, 0.04), nameBox = new(0.62, 0.22, 0.3, 0.04);

        main.Assignments.NewCommand.Execute(null);
        main.Assignments.Name = "합성 학습지";
        main.Assignments.AssignedOn = new DateTime(2026, 5, 1);
        main.Assignments.FixedGrade = 2;
        main.Assignments.Classes.Single().Selected = true;
        main.Assignments.AddRegion(RegionKind.ClassNo, 0, classBox);
        main.Assignments.AddRegion(RegionKind.StudentNumber, 0, numberBox);
        main.Assignments.AddRegion(RegionKind.Name, 0, nameBox);
        main.Assignments.SaveCommand.Execute(null);
        Assert.Null(main.Assignments.Problem);
        var assignment = main.Assignments.Selected!;

        var src = Path.Combine(_dir, "src");
        (string Class, string Number, string Name)[] sheets =
        [
            ("2학년 ( 2 )반", "학번 2201", "이름 가상하나"),   // 자동
            ("2학년 ( 1 )반", "학번 2202", "이름 가상두리"),   // 반·학번 어긋남 → 확인
            ("2학년 ( 2 )반", "학번", "이름"),                // 빈 칸 → 확인
        ];
        for (var i = 0; i < sheets.Length; i++)
            SyntheticText.Page(Path.Combine(src, $"{i + 1:00}.jpg"),
                [(classBox.X, classBox.Y, classBox.Width, classBox.Height, sheets[i].Class, true),
                 (numberBox.X, numberBox.Y, numberBox.Width, numberBox.Height, sheets[i].Number, true),
                 (nameBox.X, nameBox.Y, nameBox.Width, nameBox.Height, sheets[i].Name, true)]);
        new ScanImporter(new AssignmentRepository(db)).Import(assignment, AssignmentFolders.For(work, assignment), [src]);
        main.Linking.Refresh();

        await main.Linking.RecognizeAllCommand.ExecuteAsync(null);

        Assert.Null(main.Linking.Problem);
        Assert.Equal([LinkStatus.Auto, LinkStatus.NeedsReview, LinkStatus.NeedsReview], main.Linking.Rows.Select(r => r.Status!.Value));
        Assert.Equal("2201", main.Linking.Rows[0].Linked?.StudentNumber);
        Assert.NotNull(main.Linking.Rows[1].Note);
        Assert.Equal("2202", main.Linking.Rows[1].ChoiceOptions[0].StudentNumber);

        Render(main, Path.Combine(Path.GetTempPath(), "songeul-render", "linking.png"));
    }

    private static void Render(MainViewModel main, string path)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                var window = new MainWindow
                {
                    DataContext = main, WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false,
                };
                window.Show();
                main.Linking.SelectedRow = main.Linking.Rows[1];
                ((System.Windows.Controls.TabControl)window.FindName("MainTabs")).SelectedIndex = 3;
                window.UpdateLayout();
                // 다른 테스트 스레드가 만든 Application 아래에서는 창이 배치되지 않을 수 있다. 그때는 캡처만 건너뛴다.
                if (window.ActualWidth < 1)
                {
                    window.Close();
                    return;
                }
                var bitmap = new RenderTargetBitmap((int)Math.Max(1, window.ActualWidth), (int)Math.Max(1, window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var file = File.Create(path)) encoder.Save(file);
                window.Close();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
