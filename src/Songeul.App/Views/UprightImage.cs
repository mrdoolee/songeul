using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Songeul.App.Views;

/// <summary>
/// 스캔 이미지를 EXIF 방향대로 바로 세워 읽는다. 개인정보 제거(Redactor)·식별 칸 읽기도 EXIF 방향을 따르므로,
/// 화면에서 그리고 확인하는 좌표가 실제로 지우는 좌표와 같아진다. 파일을 잠그지 않는다.
/// </summary>
public static class UprightImage
{
    /// <summary>바로 세운 이미지. decodeWidth가 있으면 세운 뒤 너비가 그 정도가 되게 줄여 읽는다. 열 수 없으면 null.</summary>
    public static BitmapSource? Load(string? path, int? decodeWidth = null)
    {
        if (path is null || !File.Exists(path)) return null;
        try
        {
            var orientation = ReadOrientation(path);
            var sideways = orientation is >= 5 and <= 8;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            // EXIF 방향을 직접 적용하므로 WPF가 따로 돌리지 않게 메타데이터 회전은 쓰지 않는다.
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth is int w)
            {
                if (sideways) bitmap.DecodePixelHeight = w;
                else bitmap.DecodePixelWidth = w;
            }
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            if (Transform(orientation) is not Transform transform) return bitmap;
            var upright = new TransformedBitmap(bitmap, transform);
            upright.Freeze();
            return upright;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or UriFormatException
                                       or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>EXIF 방향 값(1~8). 없으면 1.</summary>
    public static int ReadOrientation(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (frame.Metadata is BitmapMetadata meta && meta.ContainsQuery("System.Photo.Orientation")
                && meta.GetQuery("System.Photo.Orientation") is ushort value && value is >= 1 and <= 8)
                return value;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or InvalidOperationException
                                       or ArgumentException or UnauthorizedAccessException)
        {
        }
        return 1;
    }

    /// <summary>EXIF 방향을 바로 세우는 변환(1이면 null).</summary>
    private static Transform? Transform(int orientation) => orientation switch
    {
        2 => new ScaleTransform(-1, 1),
        3 => new RotateTransform(180),
        4 => new ScaleTransform(1, -1),
        5 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(270) } },
        6 => new RotateTransform(90),
        7 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(90) } },
        8 => new RotateTransform(270),
        _ => null,
    };
}
