using System.Diagnostics;
using Microsoft.Win32;

namespace Songeul.App.Services;

public interface IFileDialogService
{
    string? PickOpenPath(string filter);
    IReadOnlyList<string>? PickOpenPaths(string filter);
    string? PickFolder();
    string? PickSavePath(string defaultFileName, string filter);
    void OpenFolder(string path);
    void OpenLink(string url);
    void OpenFile(string path);
    void CopyText(string text);

    /// <summary>비밀이 든 글을 복사한다. Windows 클립보드 기록·클라우드 동기화에는 남기지 않는다.</summary>
    void CopySecret(string text);

    /// <summary>예·아니요 확인. 예를 고르면 true.</summary>
    bool Confirm(string title, string message);

    /// <summary>저장하지 않은 입력: 저장(예)·버리기(아니요)·머물기(취소) 중 하나.</summary>
    DraftChoice AskSaveDraft(string title, string message);

    /// <summary>알림(확인 버튼 하나).</summary>
    void Notify(string title, string message);

    /// <summary>파일을 휴지통으로 옮긴다(되살릴 수 있게).</summary>
    void MoveToRecycleBin(string file);
}

/// <summary>저장하지 않은 입력을 두고 떠날 때 교사의 선택.</summary>
public enum DraftChoice
{
    Save,
    Discard,
    Stay,
}

public sealed class FileDialogService : IFileDialogService
{
    public string? PickOpenPath(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public IReadOnlyList<string>? PickOpenPaths(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter, Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FileNames : null;
    }

    public string? PickFolder()
    {
        var dialog = new OpenFolderDialog();
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public string? PickSavePath(string defaultFileName, string filter)
    {
        var dialog = new SaveFileDialog { FileName = defaultFileName, Filter = filter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public void OpenFolder(string path)
    {
        System.IO.Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public void OpenFile(string path)
    {
        if (System.IO.File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public void CopyText(string text) => System.Windows.Clipboard.SetText(text);

    public void CopySecret(string text)
    {
        // https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats
        var data = new System.Windows.DataObject();
        data.SetText(text, System.Windows.TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new System.IO.MemoryStream(BitConverter.GetBytes(0)));
        System.Windows.Clipboard.SetDataObject(data, copy: true);
    }

    public bool Confirm(string title, string message)
    {
        var owner = System.Windows.Application.Current?.MainWindow;
        var result = owner is null
            ? System.Windows.MessageBox.Show(message, title, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No)
            : System.Windows.MessageBox.Show(owner, message, title, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No);
        return result == System.Windows.MessageBoxResult.Yes;
    }

    public DraftChoice AskSaveDraft(string title, string message)
    {
        var owner = System.Windows.Application.Current?.MainWindow;
        var result = owner is null
            ? System.Windows.MessageBox.Show(message, title, System.Windows.MessageBoxButton.YesNoCancel, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.Cancel)
            : System.Windows.MessageBox.Show(owner, message, title, System.Windows.MessageBoxButton.YesNoCancel, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.Cancel);
        return result switch
        {
            System.Windows.MessageBoxResult.Yes => DraftChoice.Save,
            System.Windows.MessageBoxResult.No => DraftChoice.Discard,
            _ => DraftChoice.Stay,
        };
    }

    public void Notify(string title, string message)
    {
        var owner = System.Windows.Application.Current?.MainWindow;
        if (owner is null) System.Windows.MessageBox.Show(message, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        else System.Windows.MessageBox.Show(owner, message, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }

    public void MoveToRecycleBin(string file)
        => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

    public void OpenLink(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }
}
