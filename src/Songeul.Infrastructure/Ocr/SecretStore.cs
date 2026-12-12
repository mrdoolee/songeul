using System.Security.Cryptography;
using System.Text;

namespace Songeul.Infrastructure.Ocr;

/// <summary>API 키 같은 비밀값을 현재 Windows 사용자만 풀 수 있게(DPAPI) 파일로 저장한다.</summary>
public sealed class SecretStore(string directory)
{
    // 예전 이름(OCR Masterpiece) 때 저장한 값도 풀 수 있게 바꾸지 않는다.
    private static readonly byte[] Entropy = "OcrMasterpiece.v2.secret"u8.ToArray();

    public static string DefaultDirectory => Path.Combine(Songeul.Core.AppPaths.DataRoot, "secrets");

    private string PathFor(string name) => System.IO.Path.Combine(directory, name + ".bin");

    public string? Get(string name)
    {
        var path = PathFor(name);
        if (!File.Exists(path)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException)
        {
            return null;
        }
    }

    public void Set(string name, string? value)
    {
        var path = PathFor(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), Entropy, DataProtectionScope.CurrentUser));
    }
}
