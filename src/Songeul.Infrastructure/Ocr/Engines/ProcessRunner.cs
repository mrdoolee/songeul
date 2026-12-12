using System.Diagnostics;
using System.Text;

namespace Songeul.Infrastructure.Ocr.Engines;

/// <summary>TimedOut: 제한 시간을 넘겨 프로세스 트리를 종료함. Started: 프로세스를 시작했는지(못 했으면 아무것도 보내지 않음).</summary>
public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut, bool Started = true);

public interface IProcessRunner
{
    /// <param name="removeEnvironment">자식 프로세스 환경에서 지울 변수 이름(다른 계정·게이트웨이로 새지 않게).</param>
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string? stdin, string workingDirectory,
        TimeSpan timeout, CancellationToken cancellation, IReadOnlyList<string>? removeEnvironment = null);
}

/// <summary>
/// 콘솔 프로그램을 실행한다. stdin은 쓴 뒤 바로 닫는다(Codex가 입력을 기다리지 않게).
/// 제한 시간은 시작부터 끝까지(입력 쓰기 포함) 적용하고, 취소·제한 시간이면 프로세스 트리를 끝낸다.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string? stdin, string workingDirectory,
        TimeSpan timeout, CancellationToken cancellation, IReadOnlyList<string>? removeEnvironment = null)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var name in removeEnvironment ?? []) psi.Environment.Remove(name);

        using var process = new Process { StartInfo = psi };
        cancellation.ThrowIfCancellationRequested();
        try
        {
            if (!process.Start()) return new ProcessResult(-1, "", "프로그램을 시작하지 못했습니다.", false, Started: false);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new ProcessResult(-1, "", ex.Message, false, Started: false);
        }

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timer.CancelAfter(timeout);
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            try
            {
                if (stdin is not null) await process.StandardInput.WriteAsync(stdin.AsMemory(), timer.Token).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // 프로세스가 입력을 읽기 전에 끝남 — 종료 코드로 판단한다.
            }
            finally
            {
                try { process.StandardInput.Close(); } catch (IOException) { }
            }
            await process.WaitForExitAsync(timer.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            return new ProcessResult(-1, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), TimedOut: true);
        }
        try
        {
            // 끝난 뒤에도 자식이 출력 파이프를 붙잡고 있으면 오래 기다리지 않는다.
            await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(15), cancellation).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            return new ProcessResult(process.ExitCode, stdout.IsCompletedSuccessfully ? stdout.Result : "", stderr.IsCompletedSuccessfully ? stderr.Result : "", TimedOut: true);
        }
        return new ProcessResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), false);
    }

    /// <summary>PATH 형식 문자열의 각 폴더에 둔 name.exe 후보 경로(있는지는 보지 않는다). 찾기는 CliLocator가 한다.</summary>
    public static IEnumerable<string> OnPath(string name, string pathVariable)
    {
        foreach (var dir in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate;
            try
            {
                candidate = Path.Combine(dir.Trim('"'), name + ".exe");
            }
            catch (ArgumentException)
            {
                continue;
            }
            yield return candidate;
        }
    }
}

/// <summary>엔진 호출마다 쓰는 빈 임시 작업 폴더. Dispose에서 지운다.</summary>
public sealed class ScratchFolder : IDisposable
{
    public string Path { get; }

    private readonly FileStream _lock;

    /// <summary>
    /// 임시 폴더 아래 새 작업 폴더를 만든다. 쓰는 동안 폴더 옆 잠금 파일(폴더 이름 + .lock)을 열어 두어, 정리할 때
    /// 다른 세션이 아직 쓰는 폴더를 지우지 않게 한다(폴더 안에 두지 않아 OCR 도구가 보지 않는다).
    /// </summary>
    public ScratchFolder(string prefix = "songeul-ocr-", string? tempRoot = null)
    {
        Path = System.IO.Path.Combine(tempRoot ?? System.IO.Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        _lock = new FileStream(LockPath(Path), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        Directory.CreateDirectory(Path);
    }

    private static string LockPath(string dir) => dir + ".lock";

    /// <summary>앱이 임시 폴더에 만드는 작업 폴더 이름 앞부분(OCR·HWPX 작업, PDF 쪽 그림).</summary>
    public static readonly string[] Prefixes = ["songeul-ocr-", "songeul-pdf-"];

    /// <summary>이보다 오래 손대지 않은 작업 폴더만 남은 것으로 본다(OCR·변환·PDF 쪽 그림 작업은 몇 분 안에 끝난다).</summary>
    public static readonly TimeSpan LeftoverAge = TimeSpan.FromHours(6);

    /// <summary>
    /// 앱이 갑자기 꺼져 남은 작업 폴더(제거 전 쪽 그림, 학생 이름이 든 변환 자료)를 지운다. 이 앱이 만드는 이름
    /// (앞부분 + 32자리 16진수)이고 LeftoverAge보다 오래된 것만 지워, 다른 프로그램의 폴더나 다른 세션에서
    /// 돌고 있는 작업은 건드리지 않는다. 지운 폴더 수를 돌려준다.
    /// </summary>
    public static int PurgeLeftovers(string? tempRoot = null, DateTime? nowUtc = null)
    {
        var root = tempRoot ?? System.IO.Path.GetTempPath();
        var cutoff = (nowUtc ?? DateTime.UtcNow) - LeftoverAge;
        var removed = 0;
        foreach (var prefix in Prefixes)
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(root, prefix + "*"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var dir in dirs)
            {
                var suffix = System.IO.Path.GetFileName(dir)[prefix.Length..];
                if (suffix.Length != 32 || !suffix.All(Uri.IsHexDigit)) continue;
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) > cutoff || InUse(dir)) continue;
                    Directory.Delete(dir, recursive: true);
                    File.Delete(LockPath(dir));
                    removed++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return removed;
    }

    /// <summary>다른 실행(다른 세션)이 아직 쓰는 작업 폴더인지: 잠금 파일이 열려 있으면 그렇다.</summary>
    private static bool InUse(string dir)
    {
        var lockPath = LockPath(dir);
        if (!File.Exists(lockPath)) return false;
        try
        {
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _lock.Dispose();
    }
}
