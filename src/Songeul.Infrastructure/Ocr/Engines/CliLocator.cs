using System.Runtime.InteropServices;

namespace Songeul.Infrastructure.Ocr.Engines;

/// <summary>실행 파일을 찾을 때 볼 사용자 폴더와 PATH. 테스트에서는 임시 폴더로 바꿔 넣는다.</summary>
public sealed record CliPlaces(string UserProfile, string LocalAppData, string AppData, string? PathVariable,
    Architecture Arch = Architecture.X64, string? ProgramFiles = null)
{
    public static CliPlaces Current() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetEnvironmentVariable("PATH"),
        RuntimeInformation.OSArchitecture,
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// <summary>winget이 사용자별(LocalAppData)·PC 전체(Program Files)로 설치하는 두 뿌리.</summary>
    public IEnumerable<string> WingetRoots()
    {
        yield return Path.Combine(LocalAppData, "Microsoft", "WinGet");
        if (!string.IsNullOrEmpty(ProgramFiles)) yield return Path.Combine(ProgramFiles, "WinGet");
    }

    /// <summary>Codex 배포판의 대상 이름. Arm64 PC는 Arm64판을 먼저, 그다음 에뮬레이션으로 도는 x64판을 쓴다.</summary>
    public IEnumerable<string> CodexTriples()
    {
        if (Arch == Architecture.Arm64) yield return "aarch64-pc-windows-msvc";
        yield return "x86_64-pc-windows-msvc";
    }
}

/// <summary>
/// 구독 CLI(claude.exe, codex.exe)를 찾는다. 앱이 켜진 뒤 설치해 PATH가 아직 갱신되지 않았어도 찾도록 공식 설치
/// 위치를 먼저 본다. Codex는 데스크톱 앱만 설치한 PC에서도 쓸 수 있게 앱이 풀어 두는 CLI 사본까지 본다.
/// </summary>
public static class CliLocator
{
    public static string? Claude(CliPlaces p) => FirstExisting(
    [
        // irm https://claude.ai/install.ps1 | iex (공식 설치 명령)이 두는 곳
        Path.Combine(p.UserProfile, ".local", "bin", "claude.exe"),
    ], "claude", p.PathVariable,
    [
        // npm install -g @anthropic-ai/claude-code: PATH의 claude.cmd 뒤에 있는 실제 실행 파일
        .. NpmPrefixes(p, "claude").Select(prefix => Path.Combine(prefix, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe")),
        .. WingetLinks(p, "claude.exe"),
    ]);

    /// <summary>
    /// 순서: 따로 설치한 Codex CLI(공식 설치 위치, PATH, npm, winget) 다음에 Codex 데스크톱 앱의 사본. 사용자가 직접 설치·갱신하는
    /// 정식 배포판을 먼저 쓰고, 그것이 없을 때 앱 사본을 쓴다.
    /// </summary>
    public static string? Codex(CliPlaces p) => FirstExisting(
    [
        Path.Combine(p.LocalAppData, "Programs", "OpenAI", "Codex", "bin", "codex.exe"),
    ], "codex", p.PathVariable,
    [
        .. NpmCodex(p),
        .. WingetLinks(p, "codex.exe"),
        .. WingetCodexPackages(p),
    ]) ?? CodexAppCopy(Path.Combine(p.LocalAppData, "OpenAI", "Codex", "bin"));

    /// <summary>
    /// npm install -g @openai/codex: PATH에는 codex.cmd(Node 실행기)만 있고, 실제 실행 파일은 패키지의
    /// vendor\&lt;triple&gt;\(bin|codex)\codex.exe에 있다(플랫폼 패키지 @openai/codex-win32-&lt;arch&gt; 안일 수도 있다).
    /// </summary>
    private static IEnumerable<string> NpmCodex(CliPlaces p)
    {
        foreach (var prefix in NpmPrefixes(p, "codex"))
        {
            var modules = Path.Combine(prefix, "node_modules", "@openai");
            var package = Path.Combine(modules, "codex");
            foreach (var triple in p.CodexTriples())
            {
                var arch = triple.StartsWith("aarch64", StringComparison.Ordinal) ? "arm64" : "x64";
                foreach (var vendor in new[]
                         {
                             Path.Combine(package, "node_modules", "@openai", $"codex-win32-{arch}", "vendor"),
                             Path.Combine(modules, $"codex-win32-{arch}", "vendor"),
                             Path.Combine(package, "vendor"),
                         })
                foreach (var bin in new[] { "bin", "codex" })
                    yield return Path.Combine(vendor, triple, bin, "codex.exe");
            }
        }
    }

    /// <summary>
    /// npm 전역 설치 폴더(prefix): 기본값 %APPDATA%\npm과, PATH에서 name.cmd(npm 실행기)가 있는 폴더(사용자가 바꾼 prefix).
    /// Windows npm은 실행기를 prefix 바로 아래에, 패키지를 prefix\node_modules에 둔다.
    /// </summary>
    private static IEnumerable<string> NpmPrefixes(CliPlaces p, string name)
    {
        // PATH 순서(명령창에서 실제로 실행되는 것)를 따르고, 기본 폴더는 PATH에 없을 때 마지막에 본다.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exe in ProcessRunner.OnPath(name, p.PathVariable ?? ""))
        {
            var dir = Path.GetDirectoryName(exe)!;
            if (File.Exists(Path.Combine(dir, name + ".cmd")) && seen.Add(dir)) yield return dir;
        }
        var fallback = Path.Combine(p.AppData, "npm");
        if (seen.Add(fallback)) yield return fallback;
    }

    /// <summary>
    /// Codex 데스크톱 앱이 쓰는 CLI 사본(bin\&lt;해시&gt;\codex.exe) 가운데 가장 최근 것. 앱이 함께 두는 보조 프로그램
    /// (codex-code-mode-host.exe)이 있는 완전한 사본을 먼저 고른다. 없으면 null.
    /// </summary>
    public static string? CodexAppCopy(string root)
    {
        string[] dirs;
        try { dirs = Directory.GetDirectories(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        var found = new List<(string Path, DateTime Modified, bool Complete)>();
        foreach (var dir in dirs)
        {
            var exe = Path.Combine(dir, "codex.exe");
            try
            {
                if (!File.Exists(exe)) continue;
                var modified = new[] { File.GetLastWriteTimeUtc(exe), Directory.GetLastWriteTimeUtc(dir) }.Max();
                found.Add((exe, modified, File.Exists(Path.Combine(dir, "codex-code-mode-host.exe"))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return found.OrderByDescending(f => f.Complete).ThenByDescending(f => f.Modified).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Path).FirstOrDefault();
    }

    /// <summary>winget이 PATH에 거는 바로가기(심볼릭 링크, 사용자별·PC 전체). 찾으면 링크가 가리키는 실제 파일로 바꾼다.</summary>
    private static IEnumerable<string> WingetLinks(CliPlaces p, string name) => p.WingetRoots().Select(root => Path.Combine(root, "Links", name));

    /// <summary>
    /// winget install OpenAI.Codex가 링크를 못 걸었을 때 풀어 두는 곳. 같은 폴더의 codex-로 시작하는 보조 프로그램은 CLI가
    /// 아니므로 codex.exe나 이 PC 아키텍처의 codex-&lt;triple&gt;.exe만 고른다.
    /// </summary>
    private static IEnumerable<string> WingetCodexPackages(CliPlaces p)
    {
        foreach (var root in p.WingetRoots())
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(Path.Combine(root, "Packages"), "OpenAI.Codex_*"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var dir in dirs.Order(StringComparer.OrdinalIgnoreCase))
            {
                yield return Path.Combine(dir, "codex.exe");
                foreach (var triple in p.CodexTriples()) yield return Path.Combine(dir, $"codex-{triple}.exe");
            }
        }
    }

    private static string? FirstExisting(IEnumerable<string> before, string name, string? pathVariable, IEnumerable<string> after)
        => before.Concat(ProcessRunner.OnPath(name, pathVariable ?? "")).Concat(after).Select(Real).FirstOrDefault(p => p is not null);

    /// <summary>있는 파일이면 그 경로를, 심볼릭 링크면 가리키는 실제 파일 경로를 돌려준다. 없거나 링크가 깨졌으면 null.</summary>
    private static string? Real(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            if (file.LinkTarget is null) return file.FullName;
            return file.ResolveLinkTarget(returnFinalTarget: true) is FileSystemInfo target && target.Exists ? target.FullName : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
