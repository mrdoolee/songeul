using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Songeul.App.Views;

/// <summary>파일 경로 → 작은 미리보기 이미지. 파일을 잠그지 않는다.</summary>
public sealed class ThumbnailConverter : IValueConverter
{
    public int Width { get; set; } = 120;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path)) return null;
        return UprightImage.Load(path, Width);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
