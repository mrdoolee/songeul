namespace Songeul.Core;

/// <summary>
/// 앱 자료가 놓이는 폴더. 프로그램 이름이 OCR Masterpiece이던 때부터 쓰던 PC는 예전 폴더를 그대로 쓴다
/// (DB에 스캔 사본의 전체 경로가 들어 있어 옮기면 어긋난다). DB·비밀값·과제 폴더는 항상 같은 이름을 쓴다.
/// </summary>
public static class AppPaths
{
    public const string FolderName = "Songeul";
    public const string LegacyFolderName = "OcrMasterpiece";

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>DB(app.db)와 비밀값(secrets)이 놓이는 폴더.</summary>
    public static string DataRoot => Path.Combine(LocalAppData, ChooseFolder(LocalAppData));

    /// <summary>과제 폴더가 놓이는 문서 아래 폴더.</summary>
    public static string WorkRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), ChooseFolder(LocalAppData));

    /// <summary>새 이름의 DB가 없고 예전 이름의 DB가 있으면 예전 이름을 쓴다.</summary>
    public static string ChooseFolder(string localAppData)
        => !File.Exists(Path.Combine(localAppData, FolderName, "app.db"))
           && File.Exists(Path.Combine(localAppData, LegacyFolderName, "app.db"))
            ? LegacyFolderName
            : FolderName;
}
