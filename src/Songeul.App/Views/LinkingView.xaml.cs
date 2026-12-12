using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;
using Songeul.App.ViewModels;

namespace Songeul.App.Views;

public partial class LinkingView : UserControl
{
    private LinkingViewModel? _vm;

    public LinkingView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
            _vm = DataContext as LinkingViewModel;
            if (_vm is not null) _vm.PropertyChanged += OnVmChanged;
        };
    }

    /// <summary>다음 제출 건으로 넘어가면 바로 학번·이름을 칠 수 있게 검색 칸에 커서를 둔다.</summary>
    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LinkingViewModel.SelectedRow) || !IsVisible) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (SearchBox.IsVisible) SearchBox.Focus();
        });
    }
}
