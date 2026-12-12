using System.Windows;
using System.Windows.Controls;
using Songeul.App.Views;

namespace Songeul.App.Tests;

[Collection("Wpf")]
public class StepNavTests
{
    /// <summary>단계 셋을 넣은 화면과 그 단계 바.</summary>
    private static (StepNav Nav, StepSection[] Sections) Page()
    {
        var sections = new[] { "1", "2", "3" }.Select(n => new StepSection { Number = n, Title = "단계 " + n }).ToArray();
        var panel = new StackPanel();
        foreach (var s in sections) panel.Children.Add(s);
        var scroll = new ScrollViewer { Content = panel };
        var nav = new StepNav { Target = scroll };
        return (nav, sections);
    }

    [Fact]
    public void Shows_one_section_at_a_time_and_links_neighbours()
        => WpfThread.Run(() =>
        {
            var (nav, s) = Page();
            Assert.Same(s[0], nav.Current);
            Assert.Equal([false, true, true], s.Select(x => x.IsHiddenPage));
            Assert.True(s.All(x => x.IsPaged));
            Assert.Null(s[0].PreviousSection);
            Assert.Same(s[1], s[0].NextSection);
            Assert.Null(s[2].NextSection);

            nav.GoTo("3");
            Assert.Same(s[2], nav.Current);
            Assert.Equal([true, true, false], s.Select(x => x.IsHiddenPage));
        });

    [Fact]
    public void Hidden_sections_are_skipped_and_the_current_one_moves_on()
        => WpfThread.Run(() =>
        {
            var (nav, s) = Page();
            nav.GoTo(s[1]);
            var changes = 0;
            nav.CurrentChanged += _ => changes++;

            s[1].Visibility = Visibility.Collapsed;   // 예: 정정 목록이 비어 숨겨진 단계
            Assert.Same(s[2], nav.Current);
            Assert.Same(s[2], s[0].NextSection);
            Assert.Same(s[0], s[2].PreviousSection);
            Assert.Equal(1, changes);

            nav.GoTo(s[1]);   // 숨긴 단계로는 가지 않는다
            Assert.Same(s[2], nav.Current);

            s[2].Visibility = Visibility.Collapsed;
            Assert.Same(s[0], nav.Current);   // 뒤가 없으면 앞 단계로
            Assert.Null(s[0].NextSection);

            s[1].Visibility = Visibility.Visible;
            Assert.Same(s[0], nav.Current);
            Assert.Same(s[1], s[0].NextSection);
        });
}
