using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Songeul.App.ViewModels;

namespace Songeul.App.Views;

public partial class ScanImportView : UserControl
{
    public ScanImportView() => InitializeComponent();

    /// <summary>끌어온 것 중 가져올 수 있는 파일·폴더 경로.</summary>
    private static string[] DroppedPaths(DragEventArgs e)
        => e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths
            ? paths.Where(p => Directory.Exists(p) || ScanImportViewModel.IsScanFile(p)).ToArray()
            : [];

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var ok = DataContext is ScanImportViewModel { Assignment: not null, IsBusy: false } && DroppedPaths(e).Length > 0;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropZone.Opacity = ok ? 1 : 0.85;
        DropZone.BorderThickness = new Thickness(ok ? 3 : 2);
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        DropZone.Opacity = 0.85;
        DropZone.BorderThickness = new Thickness(2);
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        OnDragLeave(sender, e);
        e.Handled = true;
        if (DataContext is not ScanImportViewModel vm || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        await vm.ImportDroppedAsync(paths);
    }
}

public sealed class FileNameConverter : IValueConverter
{
    public static FileNameConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string path ? Path.GetFileName(path) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
