using Songeul.Infrastructure.Ocr.Engines;

namespace Songeul.Infrastructure.Tests.Ocr;

public sealed class ScratchFolderTests
{
    /// <summary>
    /// 앱이 갑자기 꺼져 남은 작업 폴더(제거 전 쪽 그림 등)는 다음 시작 때 지운다. 최근 폴더(다른 세션에서 도는 작업)와
    /// 이름 꼴이 다른 폴더는 건드리지 않는다.
    /// </summary>
    [Fact]
    public void Purge_removes_only_old_leftover_work_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"songeul-scratch-test-{Guid.NewGuid():N}");
        try
        {
            string Make(string name, bool old)
            {
                var dir = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
                File.WriteAllText(Path.Combine(dir, "1.png"), "page");
                if (old) Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow.AddDays(-1));
                return dir;
            }
            var ocr = Make("songeul-ocr-" + Guid.NewGuid().ToString("N"), old: true);
            var pdf = Make("songeul-pdf-" + Guid.NewGuid().ToString("N"), old: true);
            var running = Make("songeul-ocr-" + Guid.NewGuid().ToString("N"), old: false);
            var lookalike = Make("songeul-ocr-backup", old: true);
            var other = Make("someone-else", old: true);
            // 다른 세션이 아직 쓰는(잠금을 연) 오래된 작업 폴더
            using var busy = new ScratchFolder("songeul-ocr-", root);
            File.WriteAllText(Path.Combine(busy.Path, "1.png"), "page");
            Directory.SetLastWriteTimeUtc(busy.Path, DateTime.UtcNow.AddDays(-1));

            Assert.Equal(2, ScratchFolder.PurgeLeftovers(root));
            Assert.True(Directory.Exists(busy.Path));
            Assert.False(Directory.Exists(ocr));
            Assert.False(Directory.Exists(pdf));
            Assert.True(Directory.Exists(running));
            Assert.True(Directory.Exists(lookalike));
            Assert.True(Directory.Exists(other));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
