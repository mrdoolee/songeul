using System.Diagnostics;
using System.Text;
using Songeul.Core.Ocr;

namespace Songeul.Infrastructure.Ocr.Engines;

/// <summary>
/// 눈에 보이는 PowerShell 창에서 실행할 명령. Script는 고정된 PowerShell 코드이고, 실행 파일 경로처럼 PC마다 다른 값은
/// 스크립트에 끼워 넣지 않고 SetEnvironment로 넘겨 $env:로 읽는다(경로의 따옴표·특수 문자가 코드가 되지 않게).
/// </summary>
public sealed record TerminalCommand(string Script, IReadOnlyList<string> RemoveEnvironment, IReadOnlyDictionary<string, string> SetEnvironment);

/// <summary>
/// 구독 CLI 설치·로그인을 교사가 터미널을 직접 열지 않고 시작하게 한다. 각 회사의 공식 설치 명령과 CLI의 자체 로그인
/// 명령만 눈에 보이는 창에서 실행한다. 앱은 설치 파일을 내려받지 않고, 로그인 정보를 읽거나 보관하지 않는다.
/// </summary>
public static class EngineSetup
{
    /// <summary>Claude Code 공식 설치 명령(https://claude.ai/install.ps1).</summary>
    public const string ClaudeInstall = "irm https://claude.ai/install.ps1 | iex";

    /// <summary>Codex CLI의 winget 패키지(OpenAI 배포).</summary>
    public const string CodexInstall = "winget install --id OpenAI.Codex --exact --source winget";

    /// <summary>설치·로그인 단추를 쓰는 엔진(구독 CLI를 실행하는 엔진).</summary>
    public static bool HasCli(EngineKind kind) => kind is EngineKind.Claude or EngineKind.Codex;

    /// <summary>이 PC에서 그 엔진의 CLI 실행 파일. 없으면 null.</summary>
    public static string? Locate(EngineKind kind) => kind switch
    {
        EngineKind.Claude => ClaudeCliEngine.DefaultExecutable(),
        EngineKind.Codex => CodexCliEngine.DefaultExecutable(),
        _ => null,
    };

    public static TerminalCommand Install(EngineKind kind) => kind switch
    {
        EngineKind.Claude => Command("Claude Code를 공식 설치 명령으로 설치합니다.", ClaudeInstall,
            "설치가 끝나면 이 창을 닫고 손글에서 [로그인]을 누르세요.", ClaudeCliEngine.IsolatedEnvironment),
        EngineKind.Codex => Command("Codex CLI를 winget으로 설치합니다(OpenAI 배포).", CodexInstall,
            "설치가 끝나면 이 창을 닫고 손글에서 [로그인]을 누르세요.", CodexCliEngine.IsolatedEnvironment),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "설치할 CLI가 없는 엔진입니다."),
    };

    /// <summary>로그인 창에서 실행할 프로그램 경로를 담는 환경 변수.</summary>
    public const string ProgramVariable = "SONGEUL_CLI";

    /// <summary>
    /// 찾은 CLI의 자체 로그인 명령. Claude는 기본값인 구독(claude.ai) 로그인을 연다. Codex는 로그인 정보를 계정 확인이 읽는
    /// 파일(~/.codex/auth.json)에 쓰도록 한다(설정이 키체인 저장이어도 손글이 계정을 구별할 수 있게).
    /// </summary>
    public static TerminalCommand Login(EngineKind kind, string executable)
    {
        var (intro, args, removed) = kind switch
        {
            EngineKind.Claude => ("Claude 구독 계정으로 로그인합니다. 브라우저에 Anthropic 로그인 화면이 열립니다.",
                "auth login", ClaudeCliEngine.IsolatedEnvironment),
            EngineKind.Codex => ("ChatGPT 계정으로 Codex에 로그인합니다. 브라우저에 OpenAI 로그인 화면이 열립니다.",
                "login -c " + CodexCliEngine.FileCredentialStore, CodexCliEngine.IsolatedEnvironment),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "로그인할 CLI가 없는 엔진입니다."),
        };
        var script = string.Join("\n",
        [
            $"Write-Host {Quote(intro)}",
            $"Write-Host ('> ' + $env:{ProgramVariable} + {Quote(" " + args)}) -ForegroundColor Cyan",
            "Write-Host ''",
            $"& $env:{ProgramVariable} {args}",
            "Write-Host ''",
            $"Write-Host {Quote(Done)} -ForegroundColor Green",
        ]);
        return new TerminalCommand(script, removed, new Dictionary<string, string> { [ProgramVariable] = executable });
    }

    private const string Done = "로그인이 끝나면 이 창을 닫고 손글에서 [계정 확인]을 누르세요.";

    /// <summary>안내 → 실행할 명령(창에 그대로 보임) → 실행 → 다음 할 일 순서의 스크립트.</summary>
    private static TerminalCommand Command(string intro, string command, string after, IReadOnlyList<string> removeEnvironment)
        => new(string.Join("\n",
        [
            $"Write-Host {Quote(intro)}",
            $"Write-Host {Quote("> " + command)} -ForegroundColor Cyan",
            "Write-Host ''",
            command,
            "Write-Host ''",
            $"Write-Host {Quote(after)} -ForegroundColor Green",
        ]), removeEnvironment, new Dictionary<string, string>());

    /// <summary>PowerShell 작은따옴표 문자열(안의 작은따옴표는 두 번 써서 그대로 둔다).</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "''") + "'";

    /// <summary>
    /// Windows PowerShell 창을 새로 띄우는 시작 정보. 스크립트는 -EncodedCommand(UTF-16 Base64)로 넘겨 경로의 공백·따옴표·한글이
    /// 깨지지 않게 하고, 끝난 뒤에도 창을 닫지 않아(-NoExit) 결과를 읽을 수 있게 한다. 다른 계정·게이트웨이 설정은 창의 환경에서 뺀다.
    /// 실행 정책은 바꾸지 않는다(설치 명령은 스크립트 파일이 아니라 iex로 실행되므로 필요 없다).
    /// </summary>
    public static ProcessStartInfo StartInfo(TerminalCommand command, string? systemDirectory = null)
    {
        var system = systemDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.System);
        var psi = new ProcessStartInfo(Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var a in new[] { "-NoLogo", "-NoProfile", "-NoExit", "-EncodedCommand", Encode(command.Script) })
            psi.ArgumentList.Add(a);
        foreach (var name in command.RemoveEnvironment) psi.Environment.Remove(name);
        foreach (var (name, value) in command.SetEnvironment) psi.Environment[name] = value;
        return psi;
    }

    public static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
}

/// <summary>설치·로그인 창을 띄운다. 테스트에서는 가짜로 바꾼다.</summary>
public interface ITerminalLauncher
{
    /// <summary>창을 띄웠으면 null, 못 띄웠으면 이유.</summary>
    string? Launch(TerminalCommand command);
}

public sealed class TerminalLauncher : ITerminalLauncher
{
    public string? Launch(TerminalCommand command)
    {
        try
        {
            // 콘솔이 없는 WPF 앱에서 콘솔 프로그램을 시작하면 새 콘솔 창이 열린다. 창은 교사가 닫는다.
            using var process = Process.Start(EngineSetup.StartInfo(command));
            return process is null ? "PowerShell 창을 열지 못했습니다." : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return "PowerShell 창을 열지 못했습니다: " + ex.Message;
        }
    }
}
