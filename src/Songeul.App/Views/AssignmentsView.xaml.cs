using System.Windows.Controls;
using Songeul.App.ViewModels;

namespace Songeul.App.Views;

public partial class AssignmentsView : UserControl
{
    public AssignmentsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is AssignmentsViewModel old) old.DraftStarted -= OnDraftStarted;
            if (e.NewValue is AssignmentsViewModel vm) vm.DraftStarted += OnDraftStarted;
        };
    }

    /// <summary>‘새 과제’·‘설정 복사해 새로’로 새 입력을 시작하면 다음 하위 단계(기본 정보 · 대상 학생)로 넘어간다.</summary>
    private void OnDraftStarted() => Nav.GoTo("2");
}
