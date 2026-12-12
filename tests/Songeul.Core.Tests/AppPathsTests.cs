using Songeul.Core;

namespace Songeul.Core.Tests;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"songeul-paths-{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Db(string folder)
    {
        Directory.CreateDirectory(Path.Combine(_dir, folder));
        File.WriteAllText(Path.Combine(_dir, folder, "app.db"), "");
    }

    [Fact]
    public void New_pc_uses_the_new_name()
    {
        Assert.Equal("Songeul", AppPaths.ChooseFolder(_dir));
        // DB 없이 폴더만 남아 있는 것은 쓰던 자료가 아니다.
        Directory.CreateDirectory(Path.Combine(_dir, "OcrMasterpiece"));
        Assert.Equal("Songeul", AppPaths.ChooseFolder(_dir));
    }

    [Fact]
    public void Pc_with_old_data_keeps_the_old_folder()
    {
        Db("OcrMasterpiece");
        Assert.Equal("OcrMasterpiece", AppPaths.ChooseFolder(_dir));
        // 빈 새 폴더가 생겨도 예전 자료를 놓치지 않는다.
        Directory.CreateDirectory(Path.Combine(_dir, "Songeul"));
        Assert.Equal("OcrMasterpiece", AppPaths.ChooseFolder(_dir));
    }

    [Fact]
    public void New_data_wins_when_both_exist()
    {
        Db("OcrMasterpiece");
        Db("Songeul");
        Assert.Equal("Songeul", AppPaths.ChooseFolder(_dir));
    }
}
