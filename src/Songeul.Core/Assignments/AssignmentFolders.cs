using System.Globalization;
using System.Text;

namespace Songeul.Core.Assignments;

public sealed record AssignmentPaths(string Root, string Pending, string Done, string Unsorted);

/// <summary>과제 폴더: {작업 루트}\{학년도}-{학기}\{과제명}\처리전|처리됨|분류안됨.</summary>
public static class AssignmentFolders
{
    public const string PendingFolder = "처리전";
    public const string DoneFolder = "처리됨";
    public const string UnsortedFolder = "분류안됨";

    private static readonly char[] Invalid = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    public static string DefaultWorkRoot => AppPaths.WorkRoot;

    /// <summary>파일·폴더 이름에 쓸 수 없는 글자를 _로 바꾸고 앞뒤 공백·끝 마침표를 지운다.</summary>
    public static string SafeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
            sb.Append(Invalid.Contains(ch) || char.IsControl(ch) ? '_' : ch);
        var result = sb.ToString().Trim().TrimEnd('.').Trim();
        return result.Length == 0 ? "_" : result;
    }

    public static AssignmentPaths For(string root, Assignment a)
    {
        var dir = Path.Combine(root,
            a.Term.SchoolYear.ToString(CultureInfo.InvariantCulture) + "-" + a.Term.Semester.ToString(CultureInfo.InvariantCulture),
            a.FolderName ?? SafeName(a.Name));
        return new AssignmentPaths(dir, Path.Combine(dir, PendingFolder), Path.Combine(dir, DoneFolder), Path.Combine(dir, UnsortedFolder));
    }
}
