using System.Text;
using Songeul.Core.Ocr;
using Songeul.Infrastructure.Ocr.Engines;

namespace Songeul.Infrastructure.Tests.Ocr;

/// <summary>설치·로그인 창은 공식 명령만, 눈에 보이게, 다른 계정 설정을 뺀 환경에서 실행한다.</summary>
public sealed class EngineSetupTests
{
    [Fact]
    public void Install_uses_each_vendors_official_command()
    {
        Assert.Equal("irm https://claude.ai/install.ps1 | iex", EngineSetup.ClaudeInstall);
        Assert.Contains("\n" + EngineSetup.ClaudeInstall + "\n", EngineSetup.Install(EngineKind.Claude).Script);
        Assert.Contains("\nwinget install --id OpenAI.Codex --exact --source winget\n", EngineSetup.Install(EngineKind.Codex).Script);
        Assert.Empty(EngineSetup.Install(EngineKind.Claude).SetEnvironment);
        Assert.Throws<ArgumentOutOfRangeException>(() => EngineSetup.Install(EngineKind.Gemini));
        Assert.False(EngineSetup.HasCli(EngineKind.Gemini));
    }

    [Fact]
    public void Login_runs_the_found_program_with_its_own_login_command()
    {
        // 경로는 스크립트에 넣지 않고 환경 변수로 넘긴다. 스크립트는 경로와 상관없이 늘 같다.
        const string path = @"C:\Users\O’Brien\.local\bin\claude.exe";
        var claude = EngineSetup.Login(EngineKind.Claude, path);
        Assert.Contains("\n& $env:SONGEUL_CLI auth login\n", claude.Script);
        Assert.DoesNotContain("Brien", claude.Script);
        Assert.Equal(path, claude.SetEnvironment[EngineSetup.ProgramVariable]);
        Assert.Equal(claude.Script, EngineSetup.Login(EngineKind.Claude, @"D:\x\claude.exe").Script);
        Assert.Contains("CLAUDE_CODE_OAUTH_TOKEN", claude.RemoveEnvironment);
        Assert.Contains("CLAUDE_CODE_OAUTH_REFRESH_TOKEN", claude.RemoveEnvironment);
        Assert.Contains("CLAUDE_CODE_OAUTH_SCOPES", claude.RemoveEnvironment);

        var codex = EngineSetup.Login(EngineKind.Codex, @"C:\Codex\codex.exe");
        Assert.Contains("\n& $env:SONGEUL_CLI login -c cli_auth_credentials_store=file\n", codex.Script);
        Assert.Equal(CodexCliEngine.IsolatedEnvironment, codex.RemoveEnvironment);
    }

    [Fact]
    public void Start_info_opens_a_visible_powershell_window_that_stays_open()
    {
        var command = EngineSetup.Login(EngineKind.Codex, @"C:\Codex\codex.exe");
        var psi = EngineSetup.StartInfo(command, @"C:\Windows\System32");
        Assert.Equal(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", psi.FileName);
        Assert.False(psi.UseShellExecute);
        Assert.False(psi.CreateNoWindow);
        Assert.False(psi.RedirectStandardInput || psi.RedirectStandardOutput || psi.RedirectStandardError);
        Assert.Contains("-NoExit", psi.ArgumentList);
        Assert.DoesNotContain("-ExecutionPolicy", psi.ArgumentList);
        var encoded = psi.ArgumentList[psi.ArgumentList.IndexOf("-EncodedCommand") + 1];
        Assert.Equal(command.Script, Encoding.Unicode.GetString(Convert.FromBase64String(encoded)));
        Assert.Equal(@"C:\Codex\codex.exe", psi.Environment[EngineSetup.ProgramVariable]);
        Assert.All(CodexCliEngine.IsolatedEnvironment, name => Assert.False(psi.Environment.ContainsKey(name)));
    }

    [Fact]
    public async Task A_path_with_quotes_and_powershell_syntax_runs_only_that_program()
    {
        // 굽은 작은따옴표(’)·작은따옴표·$(…)·세미콜론이 든 폴더의 프로그램도 그 프로그램만, 정해진 인자로 실행된다.
        var root = Path.Combine(Path.GetTempPath(), $"songeul-setup-{Guid.NewGuid():N}");
        var dir = Path.Combine(root, "Pat’s 'cli' $(Write-Output INJECTED); x");
        Directory.CreateDirectory(dir);
        try
        {
            var fake = Path.Combine(dir, "codex.cmd");
            File.WriteAllText(fake, "@echo ARGS=%*\r\n");
            var psi = EngineSetup.StartInfo(EngineSetup.Login(EngineKind.Codex, fake));
            psi.ArgumentList.Remove("-NoExit");
            psi.ArgumentList.Insert(0, "-NonInteractive");
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = Path.GetTempPath();
            using var process = System.Diagnostics.Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
            var output = await stdout + await stderr;
            Assert.Contains("ARGS=login -c cli_auth_credentials_store=file", output);
            Assert.DoesNotContain("INJECTED", output.Replace("$(Write-Output INJECTED)", ""));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Encoded_scripts_keep_quotes_spaces_and_korean_when_powershell_runs_them()
    {
        var text = "선생님's 폴더 \"C:\\a b\"";
        var script = "[Console]::OutputEncoding = [Text.Encoding]::UTF8\nWrite-Output " + EngineSetup.Quote(text);
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var r = await new ProcessRunner().RunAsync(Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", EngineSetup.Encode(script)], null, Path.GetTempPath(),
            TimeSpan.FromSeconds(60), CancellationToken.None);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(text, r.StdOut.Trim());
    }
}
