using System.Runtime.InteropServices;
using Songeul.Infrastructure.Ocr.Engines;

namespace Songeul.Infrastructure.Tests.Ocr;

/// <summary>구독 CLI를 공식 설치 위치·PATH·winget·Codex 데스크톱 앱 사본 순서로 찾는다.</summary>
public sealed class CliLocatorTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"songeul-cli-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Home => Path.Combine(_root, "home");
    private string Local => Path.Combine(_root, "local");
    private string Roaming => Path.Combine(_root, "roaming");

    private CliPlaces Places(string? path = null, Architecture arch = Architecture.X64) => new(Home, Local, Roaming, path ?? "", arch);

    private static string Touch(string path, DateTime? modifiedUtc = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        if (modifiedUtc is DateTime t)
        {
            File.SetLastWriteTimeUtc(path, t);
            Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(path)!, t);
        }
        return path;
    }

    private string AppCopy(string hash, DateTime modifiedUtc, bool complete = true)
    {
        var dir = Path.Combine(Local, "OpenAI", "Codex", "bin", hash);
        if (complete) Touch(Path.Combine(dir, "codex-code-mode-host.exe"));
        return Touch(Path.Combine(dir, "codex.exe"), modifiedUtc);
    }

    [Fact]
    public void Nothing_installed_finds_nothing()
    {
        Assert.Null(CliLocator.Codex(Places()));
        Assert.Null(CliLocator.Claude(Places()));
    }

    [Fact]
    public void Codex_desktop_app_copy_is_used_when_no_cli_is_installed()
    {
        var old = AppCopy("1111aaaa", new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        var newest = AppCopy("2222bbbb", new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc));
        // 보조 프로그램이 없는 불완전한 사본은 더 최근이어도 고르지 않는다.
        AppCopy("3333cccc", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), complete: false);
        Assert.Equal(newest, CliLocator.Codex(Places()));
        Assert.NotEqual(old, CliLocator.Codex(Places()));
    }

    [Fact]
    public void An_incomplete_app_copy_is_still_used_when_it_is_the_only_one()
    {
        var only = AppCopy("4444dddd", DateTime.UtcNow, complete: false);
        Assert.Equal(only, CliLocator.CodexAppCopy(Path.Combine(Local, "OpenAI", "Codex", "bin")));
    }

    [Fact]
    public void A_separately_installed_codex_cli_wins_over_the_app_copy()
    {
        AppCopy("5555eeee", DateTime.UtcNow);
        var standalone = Touch(Path.Combine(Local, "Programs", "OpenAI", "Codex", "bin", "codex.exe"));
        Assert.Equal(standalone, CliLocator.Codex(Places()));

        File.Delete(standalone);
        var onPath = Touch(Path.Combine(_root, "tools", "codex.exe"));
        Assert.Equal(onPath, CliLocator.Codex(Places(Path.Combine(_root, "missing") + Path.PathSeparator + Path.GetDirectoryName(onPath))));
    }

    [Fact]
    public void Winget_codex_package_picks_the_cli_not_its_helper_programs()
    {
        var package = Path.Combine(Local, "Microsoft", "WinGet", "Packages", "OpenAI.Codex_Microsoft.Winget.Source_8wekyb3d8bbwe");
        Touch(Path.Combine(package, "codex-code-mode-host.exe"));
        Touch(Path.Combine(package, "codex-command-runner.exe"));
        var arm = Touch(Path.Combine(package, "codex-aarch64-pc-windows-msvc.exe"));
        var x64 = Touch(Path.Combine(package, "codex-x86_64-pc-windows-msvc.exe"));
        Assert.Equal(x64, CliLocator.Codex(Places()));
        Assert.Equal(arm, CliLocator.Codex(Places(arch: Architecture.Arm64)));
    }

    [Fact]
    public void Arm64_falls_back_to_the_x64_build_and_machine_wide_winget_is_searched()
    {
        var programFiles = Path.Combine(_root, "pf");
        var package = Path.Combine(programFiles, "WinGet", "Packages", "OpenAI.Codex_Microsoft.Winget.Source_8wekyb3d8bbwe");
        Touch(Path.Combine(package, "codex-command-runner.exe"));
        var x64 = Touch(Path.Combine(package, "codex-x86_64-pc-windows-msvc.exe"));
        Assert.Null(CliLocator.Codex(Places(arch: Architecture.Arm64)));   // PC 전체 설치 위치를 모르면 못 찾는다
        Assert.Equal(x64, CliLocator.Codex(Places(arch: Architecture.Arm64) with { ProgramFiles = programFiles }));
    }

    [Fact]
    public void Npm_codex_uses_the_native_binary_before_the_app_copy()
    {
        AppCopy("6666ffff", DateTime.UtcNow);
        var native = Touch(Path.Combine(Roaming, "npm", "node_modules", "@openai", "codex", "node_modules", "@openai", "codex-win32-x64",
            "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe"));
        Touch(Path.Combine(Roaming, "npm", "codex.cmd"));
        Assert.Equal(native, CliLocator.Codex(Places(Path.Combine(Roaming, "npm"))));

        File.Delete(native);
        var legacy = Touch(Path.Combine(Roaming, "npm", "node_modules", "@openai", "codex", "vendor", "x86_64-pc-windows-msvc", "codex", "codex.exe"));
        Assert.Equal(legacy, CliLocator.Codex(Places()));
    }

    [Fact]
    public void Npm_with_a_custom_prefix_on_path_is_found_for_both_clis()
    {
        AppCopy("8888bbbb", DateTime.UtcNow);
        var prefix = Path.Combine(_root, "custom npm");
        Touch(Path.Combine(prefix, "codex.cmd"));
        Touch(Path.Combine(prefix, "claude.cmd"));
        var codex = Touch(Path.Combine(prefix, "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe"));
        var claude = Touch(Path.Combine(prefix, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"));
        // 기본 npm 폴더의 오래된 설치가 있어도 PATH에서 먼저 실행되는 사용자 지정 설치를 쓴다.
        Touch(Path.Combine(Roaming, "npm", "node_modules", "@openai", "codex", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe"));
        Touch(Path.Combine(Roaming, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"));
        var path = Path.Combine(_root, "elsewhere") + Path.PathSeparator + prefix;
        Assert.Equal(codex, CliLocator.Codex(Places(path)));
        Assert.Equal(claude, CliLocator.Claude(Places(path)));
        // 실행기(.cmd)가 없는 폴더는 npm 폴더로 보지 않는다.
        File.Delete(Path.Combine(prefix, "codex.cmd"));
        Assert.NotEqual(codex, CliLocator.Codex(Places(path)));
    }

    [Fact]
    public void Winget_links_resolve_to_their_target_and_dangling_links_are_skipped()
    {
        var links = Path.Combine(Local, "Microsoft", "WinGet", "Links");
        Directory.CreateDirectory(links);
        var target = Touch(Path.Combine(_root, "winget-pkg", "codex-x86_64-pc-windows-msvc.exe"));
        try
        {
            File.CreateSymbolicLink(Path.Combine(links, "codex.exe"), target);
        }
        catch (IOException ex) when (ex.HResult == unchecked((int)0x80070522))
        {
            // ERROR_PRIVILEGE_NOT_HELD: 개발자 모드가 꺼진 PC에서는 관리자만 링크를 만든다. 이때만 건너뛴다.
            output.WriteLine("심볼릭 링크를 만들 권한이 없어 건너뜀");
            return;
        }
        Assert.Equal(target, CliLocator.Codex(Places()));

        File.Delete(target);   // 링크만 남음
        var app = AppCopy("7777aaaa", DateTime.UtcNow);
        Assert.Equal(app, CliLocator.Codex(Places()));
    }

    [Fact]
    public void Claude_official_installer_location_then_path_then_npm()
    {
        var npm = Touch(Path.Combine(Roaming, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"));
        Assert.Equal(npm, CliLocator.Claude(Places()));

        var onPath = Touch(Path.Combine(_root, "tools", "claude.exe"));
        Assert.Equal(onPath, CliLocator.Claude(Places(Path.GetDirectoryName(onPath))));

        var native = Touch(Path.Combine(Home, ".local", "bin", "claude.exe"));
        Assert.Equal(native, CliLocator.Claude(Places(Path.GetDirectoryName(onPath))));
    }

    [Fact]
    public void Claude_desktop_app_is_not_mistaken_for_claude_code()
    {
        // 데스크톱 앱(채팅 앱)의 claude.exe는 Claude Code가 아니므로 그 설치 위치는 보지 않는다.
        Touch(Path.Combine(Local, "AnthropicClaude", "claude.exe"));
        Touch(Path.Combine(Local, "Packages", "Claude_pzs8sxrjxfjjc", "claude.exe"));
        Assert.Null(CliLocator.Claude(Places()));
    }
}
