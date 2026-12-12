using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Songeul.App.Views;

/// <summary>null·빈 문자열이면 Collapsed.</summary>
public sealed class NullToCollapsedConverter : IValueConverter
{
    public static readonly NullToCollapsedConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is null || value is string { Length: 0 } ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>"ok"·"warn"·"danger"·"info"·그 밖 → 칩 스타일.</summary>
public sealed class ToneToChipStyleConverter : IValueConverter
{
    public static readonly ToneToChipStyleConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Application.Current?.TryFindResource((value as string) switch
        {
            "ok" => "ChipOk",
            "warn" => "ChipWarn",
            "danger" => "ChipDanger",
            "info" => "ChipBlue",
            _ => "Chip",
        });

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>0이면 Collapsed.</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public static readonly CountToVisibilityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>null·빈 문자열이 아니면 true (단계 완료 표시용).</summary>
public sealed class HasValueConverter : IValueConverter
{
    public static readonly HasValueConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not null && value is not string { Length: 0 } && !(value is int n && n == 0);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>값이 있으면 Collapsed (비었을 때 안내문을 보일 때).</summary>
public sealed class HasValueToCollapsedConverter : IValueConverter
{
    public static readonly HasValueToCollapsedConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => (bool)HasValueConverter.Instance.Convert(value, targetType, parameter, culture) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// 화면 스크롤 영역 높이에서 머리 몫(ConverterParameter, 기본 150)을 뺀 높이. 작업 영역이 한 화면에 꼭 맞게 한다(최소 520).
/// </summary>
public sealed class ViewportFitConverter : IValueConverter
{
    public static readonly ViewportFitConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var offset = parameter is string p && double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var o) ? o : 150;
        return value is double h && h > 0 ? Math.Max(520, h - offset) : 720.0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// 나란히 놓는 칸 하나의 너비: [보이는 너비, 칸 수]. 한 화면에 ConverterParameter개까지 채우고(칸 오른쪽 여백 10 포함),
/// 그보다 많으면 같은 너비로 이어져 옆으로 스크롤된다.
/// </summary>
public sealed class TileWidthConverter : IMultiValueConverter
{
    public static readonly TileWidthConverter Instance = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var perView = parameter is string p && int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 2;
        if (values.Length < 2 || values[0] is not double width || width <= 0 || values[1] is not int count || count <= 0) return double.NaN;
        var shown = Math.Min(count, perView);
        return Math.Max(120, width / shown - 10);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>화면 스크롤 영역 높이에서 ConverterParameter만큼 뺀 최소 높이(0 이상). 짧은 단계도 화면 아래까지 채운다.</summary>
public sealed class ViewportMinConverter : IValueConverter
{
    public static readonly ViewportMinConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var offset = parameter is string p && double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var o) ? o : 0;
        return value is double h && h > 0 ? Math.Max(0, h - offset) : 0.0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>false면 Visible(조건이 빠졌을 때 경고를 보일 때).</summary>
/// <summary>접힌 사이드바(true)면 좁은 너비, 아니면 넓은 너비. 매개변수 "좁은|넓은".</summary>
public sealed class SidebarWidthConverter : IValueConverter
{
    public static readonly SidebarWidthConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "72|252").Split('|');
        return double.Parse(value is true ? parts[0] : parts[1], CultureInfo.InvariantCulture);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class FalseToVisibleConverter : IValueConverter
{
    public static readonly FalseToVisibleConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is false ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>[저장한 과제, 가져온 제출 건 수] → 과제는 있는데 스캔이 없으면 Visible.</summary>
public sealed class SavedWithoutScansConverter : IMultiValueConverter
{
    public static readonly SavedWithoutScansConverter Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
        => values.Length == 2 && values[0] is not null && values[0] != DependencyProperty.UnsetValue && values[1] is 0
            ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
