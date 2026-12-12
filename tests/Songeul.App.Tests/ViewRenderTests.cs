using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.App.ViewModels;
using Songeul.App.Views;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.Tests;

[Collection("Wpf")]
public class ViewRenderTests
{
    /// <summary>
    /// 메인 창 XAML이 로드·바인딩·렌더링되는지 확인한다. 화면을 캡처하지 않고 창 내용만 PNG로 그린다.
    /// 결과 경로: %TEMP%\songeul-render\main-window.png
    /// </summary>
    [Fact]
    public void Main_window_renders_offscreen()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                var dir = Path.Combine(Path.GetTempPath(), "songeul-render");
                Directory.CreateDirectory(dir);
                var db = new Database(Path.Combine(dir, $"{Guid.NewGuid():N}.db"));
                db.Migrate();
                var repo = new RosterRepository(db);
                repo.AddTerm(new Term(2026, 1));
                Core.Roster.IncomingRosterRow Row(string sn, string label, int no) =>
                    new(new Core.Roster.ValidRosterRow(no + 1, sn, "가상" + sn, 2, int.Parse(label[2..]), no, label, true), label);
                repo.Apply(new Term(2026, 1), Core.Roster.RosterDiff.Compute([],
                    [.. Enumerable.Range(1, 12).Select(i => Row($"22{i:00}", "2-2", i)), .. Enumerable.Range(1, 8).Select(i => Row($"26{i:00}", "2-6", i))]),
                    Core.Roster.RosterApplyOptions.None);

                var main = MainViewModel.Create(db, new FakeDialogs(), Path.Combine(dir, "work"));
                var window = new MainWindow
                {
                    DataContext = main,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -10000,
                    Top = -10000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                window.Show();
                window.UpdateLayout();

                main.Roster.SelectedTerm = main.Roster.Terms.FirstOrDefault();
                window.UpdateLayout();
                Save(window, Path.Combine(dir, "main-window.png"));
                SavePages(window, dir, "roster");

                var tabs = FindAll<System.Windows.Controls.TabControl>(window).ToList();
                Assert.Single(tabs);   // 화면 안에는 하위 탭 없이 단계 카드만 쌓는다

                // 과제 탭: 합성 기준 이미지 + 영역 두 개
                var reference = Path.Combine(dir, "reference.png");
                WriteBlankPage(reference, 620, 877);
                main.Assignments.ReferenceImagePath = reference;
                main.Assignments.AddRegion(Core.Assignments.RegionKind.StudentNumber, 0, new Core.Assignments.NormalizedRect(0.7, 0.17, 0.22, 0.04));
                main.Assignments.AddRegion(Core.Assignments.RegionKind.Privacy, 0, new Core.Assignments.NormalizedRect(0.68, 0.1, 0.27, 0.16));
                main.Assignments.Name = "렌더 새 과제";
                main.Assignments.Classes[0].Selected = true;
                main.Assignments.AddQuestionCommand.Execute(null);
                main.Assignments.Questions[0].Common = "탐구 질문";
                tabs[0].SelectedIndex = 1;
                WpfThread.Pump(window);
                var nav = FindAll<Views.StepNav>(window).First(n => n.IsVisible);
                Assert.Equal(3, nav.Sections.Count);   // 과제 고르기 · 기본 정보와 대상 학생 · 저장
                // 한 번에 한 단계만 펼치고, 다음 단계로 넘기면 그 단계만 보인다.
                Assert.Single(FindAll<Views.StepSection>(window), x => x.IsVisible && !x.IsHiddenPage);
                Assert.Equal("1", nav.Current?.Number);
                Assert.Equal("2", nav.Current?.NextSection?.Number);
                Assert.Null(nav.Current?.PreviousSection);
                // 단계 아래 오른쪽 ‘다음’ 버튼이 실제로 다음 단계를 펼친다.
                Press(nav.Current!, "NextPage");
                WpfThread.Pump(window);
                Assert.Equal("2", nav.Current?.Number);
                Press(nav.Current!, "PrevPage");
                WpfThread.Pump(window);
                Assert.Equal("1", nav.Current?.Number);
                SavePages(window, dir, "assignments");
                Assert.Equal("3", nav.Current?.Number);
                Assert.Null(nav.Current?.NextSection);   // 마지막 단계 아래 버튼은 다음 화면으로 간다
                Assert.Equal("3단계 스캔 가져오기", Views.StepNav.GetNextScreenTitle(nav.Current!));
                // 저장하지 않은 새 과제로 넘어가면 저장할지 묻는다(테스트 대화 상자는 ‘예’).
                Press(nav.Current!, "NextScreen");
                WpfThread.Pump(window);
                Assert.Equal(2, main.SelectedStepIndex);
                Assert.Equal("렌더 새 과제", main.Assignments.Selected?.Name);
                Press(FindAll<Views.StepNav>(window).First(n => n.IsVisible).Current!, "PrevScreen");
                WpfThread.Pump(window);
                Assert.Equal(1, main.SelectedStepIndex);
                // ‘새 과제’를 누르면 다음 하위 단계(기본 정보 · 대상 학생)로 넘어간다.
                nav = FindAll<Views.StepNav>(window).First(n => n.IsVisible);
                nav.GoTo("1");
                WpfThread.Pump(window);
                var newButton = FindAll<System.Windows.Controls.Button>(window).First(b => b.IsVisible && Equals(b.Content, "새 과제"));
                newButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                newButton.Command.Execute(null);
                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                WpfThread.Pump(window);
                Assert.Equal("2", nav.Current?.Number);
                Assert.Null(main.Assignments.Selected);

                // 왼쪽 단계 메뉴는 번호만 보이게 접었다 편다.
                var sidebar = (FrameworkElement)window.FindName("Sidebar");
                main.ToggleSidebarCommand.Execute(null);
                WpfThread.Pump(window);
                Assert.Equal(72, sidebar.ActualWidth);
                Save(window, Path.Combine(dir, "sidebar-collapsed.png"));
                main.ToggleSidebarCommand.Execute(null);
                WpfThread.Pump(window);
                Assert.Equal(268, sidebar.ActualWidth);

                // 알림은 오른쪽 아래 토스트로 뜬다(닫기 버튼 없음).
                main.Assignments.StatusMessage = "렌더 알림";
                WpfThread.Pump(window);
                var toast = (FrameworkElement)window.FindName("Toast");
                Assert.True(toast.IsVisible);
                Assert.Empty(FindAll<System.Windows.Controls.Button>(toast));

                // 알림 글 없이 끝난 작업(예: 학생 조회 연결 확인)은 빈 알림을 남기지 않고 바로 닫는다.
                main.ClearStatusMessages();
                toast.Visibility = Visibility.Collapsed;
                main.Lookup.IsBusy = true;
                WpfThread.Pump(window);
                Assert.True(toast.IsVisible);   // 작업 중 표시
                main.Lookup.IsBusy = false;
                WpfThread.Pump(window);
                Assert.False(toast.IsVisible);

                // 사이드바 아래 ‘사용 설명서’는 앱 안 설명서 창을 열고, 오른쪽 아래 푸터는 제작자 안내·오픈소스 고지를 연다.
                var guideButton = (System.Windows.Controls.Button)window.FindName("GuideButton");
                Assert.True(guideButton.IsVisible);
                var footer = (FrameworkElement)window.FindName("Footer");
                Assert.True(footer.IsVisible);
                Assert.True(footer.ActualHeight is > 20 and < 60);
                Save(window, Path.Combine(dir, "guide-footer.png"));
                guideButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var guide = Application.Current.Windows.OfType<DocumentWindow>().Single(w => w.Title == "사용 설명서");
                WpfThread.Pump(guide);
                var important = Assert.IsType<System.Windows.Documents.Section>(guide.Document.Blocks.OfType<System.Windows.Documents.Section>().First());
                Assert.Contains(MarkdownDocument.ImportantHeading, new System.Windows.Documents.TextRange(important.ContentStart, important.ContentEnd).Text);
                Assert.NotNull(important.Background);
                Assert.Contains(FindAllBlocks(guide.Document), b => b is System.Windows.Documents.Table);
                Save(guide, Path.Combine(dir, "guide-window.png"));
                guideButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Single(Application.Current.Windows.OfType<DocumentWindow>());   // 다시 눌러도 창은 하나
                ((System.Windows.Documents.Hyperlink)window.FindName("CreditLink")).RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
                var credit = Application.Current.Windows.OfType<DocumentWindow>().Single(w => w.Title == "제작자 안내");
                WpfThread.Pump(credit);
                var links = FindAllInlines(credit.Document).OfType<System.Windows.Documents.Hyperlink>().Select(h => h.NavigateUri.AbsoluteUri).ToList();
                Assert.Equal(["https://www.instagram.com/trdoolee", "https://blog.naver.com/trdoolee"], links);
                Save(credit, Path.Combine(dir, "credit-window.png"));
                ((System.Windows.Documents.Hyperlink)window.FindName("NoticesLink")).RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
                Assert.Contains(Application.Current.Windows.OfType<DocumentWindow>(), w => w.Title == "오픈소스 고지");
                ((System.Windows.Documents.Hyperlink)window.FindName("PrivacyLink")).RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
                var privacy = Application.Current.Windows.OfType<DocumentWindow>().Single(w => w.Title == "개인정보 처리방침");
                WpfThread.Pump(privacy);
                var policy = new System.Windows.Documents.TextRange(privacy.Document.ContentStart, privacy.Document.ContentEnd).Text;
                for (var n = 1; n <= 11; n++) Assert.Contains($"제{n}조(", policy);
                Assert.DoesNotContain("입력하세요]", policy);   // 초안의 빈칸이 남지 않는다
                Save(privacy, Path.Combine(dir, "privacy-window.png"));
                foreach (var w in Application.Current.Windows.OfType<DocumentWindow>().ToList()) w.Close();

                // 스캔 가져오기 탭: 2쪽 과제에 합성 3쪽 PDF
                var term = new Term(2026, 1);
                var a = new Core.Assignments.Assignment(Guid.NewGuid(), term, "렌더 과제", new DateOnly(2026, 5, 1), ["2-2"], new Core.Assignments.AssignmentSettings(2, null, []));
                var assignmentRepo = new AssignmentRepository(db);
                assignmentRepo.Create(a, []);
                var pdf = Path.Combine(dir, $"{Guid.NewGuid():N}.pdf");
                Infrastructure.Tests.Scans.TestFiles.Pdf(pdf, 3);
                new Infrastructure.Scans.ScanImporter(assignmentRepo).Import(a, Core.Assignments.AssignmentFolders.For(Path.Combine(dir, "work"), a), [pdf]);
                main.ScanImport.Assignment = a;
                tabs[0].SelectedIndex = 2;
                WpfThread.Pump(window);
                SavePages(window, dir, "scan-import");

                // 영역 · 문항: 가져온 스캔을 기준 이미지로 그리고 모든 제출 건에 겹쳐 본다.
                main.Assignments.Term = null;
                main.Assignments.Term = term;
                main.Assignments.Selected = main.Assignments.Assignments.Single(x => x.Id == a.Id);
                main.Assignments.AddRegion(Core.Assignments.RegionKind.Name, 0, new Core.Assignments.NormalizedRect(0.7, 0.17, 0.22, 0.04));
                main.Assignments.AddRegion(Core.Assignments.RegionKind.Privacy, 0, new Core.Assignments.NormalizedRect(0.68, 0.1, 0.27, 0.16));
                main.Assignments.AddQuestionFromPixels(50, 300, 900, 250, 1000, 1000);
                main.Assignments.Questions[0].Label = "탐구 질문";
                main.Assignments.Questions[0].IsObserved = true;
                main.Assignments.Questions[0].Rule = "한 문장";
                main.Assignments.AddQuestionCommand.Execute(null);
                main.Assignments.Questions[1].Area = new Core.Assignments.QuestionArea(1, new Core.Assignments.NormalizedRect(0.05, 0.1, 0.9, 0.3));
                tabs[0].SelectedIndex = 3;
                WpfThread.Pump(window);
                Assert.Equal(2, main.Assignments.ScanSubmissions.Count);
                Assert.NotNull(main.Assignments.ReferenceImagePath);
                main.Assignments.ShowRedacted = true;
                SavePages(window, dir, "regions");
                // 저장 단계: 기준 제출 건의 두 쪽 위에 영역·문항 자리를 겹쳐 보이고 문항 내용을 보인다.
                Assert.Equal(2, FindAll<Views.RegionPreview>(window).Count(x => x.IsVisible));
                FindAll<Views.StepNav>(window).First(n => n.IsVisible).GoTo("3");
                window.UpdateLayout();
                Assert.Contains(FindAll<Views.RegionEditor>(window), e => e.IsVisible && e.Mode == Views.RegionEditorMode.Questions);
                // 문항이 많아져도 왼쪽 스캔 칸은 크기·자리를 지키고 오른쪽 문항 목록만 스크롤된다.
                var regionsView = FindAll<Views.RegionsView>(window).Single(v => v.IsVisible);
                var questionEditor = (Views.RegionEditor)regionsView.FindName("QuestionEditor");
                var questionScroll = (System.Windows.Controls.ScrollViewer)regionsView.FindName("QuestionScroll");
                var editorHeight = questionEditor.ActualHeight;
                var editorTop = questionEditor.TranslatePoint(new Point(0, 0), regionsView).Y;
                for (var i = 0; i < 10; i++) main.Assignments.AddQuestionCommand.Execute(null);
                WpfThread.Pump(window);
                Assert.Equal(editorHeight, questionEditor.ActualHeight, 1);
                Assert.Equal(editorTop, questionEditor.TranslatePoint(new Point(0, 0), regionsView).Y, 1);
                Assert.True(questionScroll.ScrollableHeight > 0);
                Assert.Equal(questionScroll.ScrollableHeight, questionScroll.VerticalOffset, 1);   // 새 문항이 보이게 끝으로
                while (main.Assignments.Questions.Count > 2) main.Assignments.RemoveQuestionCommand.Execute(main.Assignments.Questions[^1]);
                WpfThread.Pump(window);
                FindAll<Views.StepNav>(window).First(n => n.IsVisible).GoTo("2");
                window.UpdateLayout();
                Assert.Equal(2, FindAll<Views.RegionPreview>(window).Count(x => x.IsVisible));

                // 학생당 4쪽 과제: 쪽 선택이 4쪽까지 나오고, 저장 전 확인에 네 쪽이 옆으로 이어진다.
                var booklet = new Core.Assignments.Assignment(Guid.NewGuid(), term, "소책자 과제", new DateOnly(2026, 5, 2), ["2-2"],
                    new Core.Assignments.AssignmentSettings(4, null, [new Core.Assignments.Region(Core.Assignments.RegionKind.Privacy, 3, new Core.Assignments.NormalizedRect(0.05, 0.05, 0.5, 0.1))]));
                assignmentRepo.Create(booklet, []);
                var bookletPdf = Path.Combine(dir, $"{Guid.NewGuid():N}.pdf");
                Infrastructure.Tests.Scans.TestFiles.Pdf(bookletPdf, 8);
                new Infrastructure.Scans.ScanImporter(assignmentRepo).Import(booklet, Core.Assignments.AssignmentFolders.For(Path.Combine(dir, "work"), booklet), [bookletPdf]);
                main.Assignments.Term = null;
                main.Assignments.Term = term;
                main.Assignments.Selected = main.Assignments.Assignments.Single(x => x.Id == booklet.Id);
                WpfThread.Pump(window);
                Assert.Equal(2, main.Assignments.ScanSubmissions.Count);
                Assert.Equal([1, 2, 3, 4], main.Assignments.PageChoices);
                main.Assignments.CurrentPageIndex = 3;
                WpfThread.Pump(window);
                Assert.Equal(main.Assignments.ScanSubmissions[0].Pages[3].WorkingPath, main.Assignments.ReferenceImagePath);
                FindAll<Views.StepNav>(window).First(n => n.IsVisible).GoTo("4");
                window.UpdateLayout();
                var bookletView = FindAll<Views.RegionsView>(window).Single(v => v.IsVisible);
                var sampleList = (System.Windows.Controls.ItemsControl)bookletView.FindName("SampleList");
                Assert.Equal(4, sampleList.Items.Count);
                Assert.Equal(4, FindAll<Views.RegionPreview>(sampleList).Count());
                SavePages(window, dir, "regions-booklet");
                main.Assignments.Selected = main.Assignments.Assignments.Single(x => x.Id == a.Id);
                WpfThread.Pump(window);

                tabs[0].SelectedIndex = 4;
                main.Linking.Assignment = a;
                WpfThread.Pump(window);
                SavePages(window, dir, "linking");

                // 답안 OCR 탭: 제거본을 만들어 첫 쪽만 승인
                var ocrRepo = new OcrRepository(db);
                var redactions = new Infrastructure.Ocr.RedactionService(ocrRepo);
                var groups = Core.Scans.PageGrouper.Group(assignmentRepo.Pages(a.Id), 2);
                foreach (var g in groups)
                    for (var i = 0; i < g.Pages.Count; i++)
                        redactions.Prepare(a, Core.Assignments.AssignmentFolders.For(Path.Combine(dir, "work"), a), g.Pages[i], i);
                redactions.SetApproved(ocrRepo.Redactions(a.Id)[0], true);
                main.Ocr.Assignment = a;
                main.Ocr.SelectedEngine = main.Ocr.EngineOptions[0];
                tabs[0].SelectedIndex = 5;
                WpfThread.Pump(window);
                SavePages(window, dir, "ocr");

                main.Accumulate.Term = term;
                tabs[0].SelectedIndex = 7;
                WpfThread.Pump(window);
                SavePages(window, dir, "accumulate");

                main.Lookup.Term = term;
                tabs[0].SelectedIndex = 8;
                WpfThread.Pump(window);
                SavePages(window, dir, "lookup");
                nav = FindAll<Views.StepNav>(window).First(n => n.IsVisible);
                Assert.Null(Views.StepNav.GetNextScreenTitle(nav.Current!));   // 마지막 화면에는 ‘다음 단계’가 없다

                main.Review.Assignment = a;
                tabs[0].SelectedIndex = 6;
                WpfThread.Pump(window);
                SavePages(window, dir, "review");
                // 전문은 접어 두고, 크게 보기를 누르면 대조 영역을 덮어 넓게 펼친다.
                FindAll<Views.StepNav>(window).First(n => n.IsVisible).GoTo("1");
                main.Review.SelectedSubmission = main.Review.Submissions.FirstOrDefault();
                WpfThread.Pump(window);
                var panel = FindAll<System.Windows.Controls.Border>(window).Single(b => b.Name == "FullTextPanel");
                Assert.False(panel.IsVisible);
                if (main.Review.SelectedPage is not null)
                {
                    main.Review.OpenFullTextCommand.Execute(null);
                    WpfThread.Pump(window);
                    Assert.True(panel.IsVisible);
                    Save(window, Path.Combine(dir, "review-fulltext.png"));
                    main.Review.CloseFullTextCommand.Execute(null);
                    WpfThread.Pump(window);
                    Assert.False(panel.IsVisible);
                }

                Assert.True(window.ActualWidth > 0);
                window.Close();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    /// <summary>단계 아래 버튼(PrevPage·NextPage·PrevScreen·NextScreen)을 누른 것처럼 명령을 실행한다.</summary>
    private static void Press(Views.StepSection section, string name)
    {
        var button = (System.Windows.Controls.Button)section.Template.FindName(name, section);
        Assert.Equal(Visibility.Visible, button.Visibility);
        var command = (System.Windows.Input.RoutedCommand)button.Command;
        Assert.True(command.CanExecute(button.CommandParameter, button));
        command.Execute(button.CommandParameter, button);
    }

    private static void WriteBlankPage(string path, int width, int height)
    {
        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            ctx.DrawRectangle(null, new Pen(Brushes.Black, 2), new Rect(width * 0.7, height * 0.1, width * 0.25, height * 0.15));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    [Fact]
    public void Markdown_keeps_list_numbers_continuations_table_cells_and_rejects_bad_links()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                var doc = MarkdownDocument.Build("""
                    3. 셋째 항목

                    4. 넷째 항목
                       - 하위 글머리
                         하위에 이어지는 줄
                       위 항목에 이어지는 글
                    5. 다섯째 항목
                       3. 하위 셋
                       4. 하위 넷

                    | 가 | 나 | 다 |
                    | --- | --- | --- |
                    | - | -- | --- |
                    | 하나 |  | c \| d |

                    [나쁜 주소](https://example.com:99999) [http 주소](http://example.com) [좋은 주소](https://example.com/a)
                    """);
                var sub = MarkdownDocument.Build("## 절\n\n1. 하나\n\n### 소제목\n\n1. 다시 하나");
                var section = Assert.IsType<System.Windows.Documents.Section>(sub.Blocks.Single());   // 소제목은 절 안에 남는다
                var subHeading = Assert.IsType<System.Windows.Documents.Paragraph>(section.Blocks.ElementAt(2));
                Assert.Equal("소제목", string.Concat(subHeading.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)));
                Assert.Equal(2, section.Blocks.OfType<System.Windows.Documents.List>().Count());      // 소제목 뒤 목록은 새로 센다

                var blocks = FindAllBlocks(doc).ToList();
                var list = blocks.OfType<System.Windows.Documents.List>().First();
                Assert.Equal(3, list.StartIndex);
                Assert.Equal(3, list.ListItems.Count);   // 빈 줄이 있어도 같은 목록
                var subNumbers = Assert.IsType<System.Windows.Documents.List>(list.ListItems.LastListItem.Blocks.LastBlock);
                Assert.Equal((TextMarkerStyle.Decimal, 3, 2), (subNumbers.MarkerStyle, subNumbers.StartIndex, subNumbers.ListItems.Count));
                var fourth = list.ListItems.ElementAt(1);
                string Text(System.Windows.Documents.TextElement e) => new System.Windows.Documents.TextRange(e.ContentStart, e.ContentEnd).Text;
                var inner = Assert.IsType<System.Windows.Documents.List>(fourth.Blocks.ElementAt(1));
                Assert.Equal("하위 글머리 하위에 이어지는 줄", string.Concat(((System.Windows.Documents.Paragraph)inner.ListItems.FirstListItem.Blocks.FirstBlock).Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)));
                Assert.Equal("위 항목에 이어지는 글", string.Concat(((System.Windows.Documents.Paragraph)fourth.Blocks.LastBlock).Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)));

                var table = blocks.OfType<System.Windows.Documents.Table>().Single();
                var cells = table.RowGroups[0].Rows[2].Cells.Select(c => Text(c).Trim()).ToList();
                Assert.Equal(["하나", "", "c | d"], cells);
                Assert.Equal(3, table.RowGroups[0].Rows.Count);   // 첫 본문의 대시 행은 남는다
                Assert.Equal("-", Text(table.RowGroups[0].Rows[1].Cells[0]).Trim());

                var links = FindAllInlines(doc).OfType<System.Windows.Documents.Hyperlink>().Select(h => h.NavigateUri.AbsoluteUri).ToList();
                Assert.Equal(["https://example.com/a"], links);
                Assert.Contains("나쁜 주소", Text(blocks.OfType<System.Windows.Documents.Paragraph>().Last()));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<System.Windows.Documents.Block> FindAllBlocks(System.Windows.Documents.FlowDocument doc)
    {
        IEnumerable<System.Windows.Documents.Block> Walk(IEnumerable<System.Windows.Documents.Block> blocks)
        {
            foreach (var b in blocks)
            {
                yield return b;
                var children = b switch
                {
                    System.Windows.Documents.Section s => Walk(s.Blocks),
                    System.Windows.Documents.List l => Walk(l.ListItems.SelectMany(i => i.Blocks)),
                    _ => [],
                };
                foreach (var c in children) yield return c;
            }
        }
        return Walk(doc.Blocks).ToList();
    }

    private static IEnumerable<System.Windows.Documents.Inline> FindAllInlines(System.Windows.Documents.FlowDocument doc)
        => FindAllBlocks(doc).OfType<System.Windows.Documents.Paragraph>().SelectMany(p => p.Inlines);

    private static void Save(Window window, string path)
    {
        if (window.ActualWidth < 1) return;
        var bitmap = new RenderTargetBitmap((int)Math.Max(1, window.ActualWidth), (int)Math.Max(1, window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>
    /// 지금 화면의 단계를 하나씩 펼쳐 창 모습(prefix-1.png …)과 스크롤 아래까지(prefix-1-full.png …)를 남긴다.
    /// 끝나면 마지막 단계가 펼쳐져 있다.
    /// </summary>
    private static void SavePages(Window window, string dir, string prefix)
    {
        window.UpdateLayout();
        var nav = FindAll<Views.StepNav>(window).First(n => n.IsVisible);
        foreach (var section in nav.Sections.Select(e => e.Section).Where(x => x.Visibility == Visibility.Visible).ToList())
        {
            nav.GoTo(section);
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            window.UpdateLayout();
            Assert.Single(nav.Sections, e => !e.Section.IsHiddenPage && e.Section.Visibility == Visibility.Visible);
            Save(window, Path.Combine(dir, $"{prefix}-{section.Number}.png"));
            SavePage(window, Path.Combine(dir, $"{prefix}-{section.Number}-full.png"));
        }
    }

    /// <summary>지금 보이는 화면의 단계 카드 전체(스크롤 아래까지)를 한 장으로 그린다.</summary>
    private static void SavePage(Window window, string path)
    {
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        window.UpdateLayout();
        var scroll = FindAll<System.Windows.Controls.ScrollViewer>(window)
            .FirstOrDefault(s => s.IsVisible && s.Name == "Scroll");
        if (scroll?.Content is not FrameworkElement content || content.ActualWidth < 1 || content.ActualHeight < 1) return;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)Math.Min(12000, content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xF8)), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            ctx.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
