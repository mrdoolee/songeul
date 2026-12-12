using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.Core.Assignments;
using Songeul.Infrastructure.Recognition;

namespace Songeul.App.Services;

/// <summary>
/// 학생 연결 화면의 쪽 미리보기와 식별 칸 그림을 빠르게 보이기 위한 캐시.
/// 쪽은 한 번만(줄인 크기로) 디코딩하고, 칸 그림은 그 쪽에서 잘라 따로 보관한다.
/// 디코딩은 백그라운드 스레드에서 하고 결과 그림은 Freeze해 화면 스레드에서 그대로 쓴다. 화면 표시만 하며 PC 밖으로 보내지 않는다.
/// </summary>
public sealed class ScanImageCache(int decodeWidth = 1400, int pageCapacity = 12, int cropCapacity = 4000)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Task<GrayImage?>> _pages = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _pageOrder = new();
    private readonly Dictionary<(string Key, NormalizedRect Rect), BitmapSource> _crops = [];
    private readonly Dictionary<string, BitmapSource> _previews = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _previewOrder = new();

    public int DecodeWidth { get; } = decodeWidth;

    /// <summary>Clear할 때마다 늘어난다. 비우기 전에 시작한 요청의 결과는 저장하지 않는다.</summary>
    private int _generation;

    /// <summary>
    /// 같은 경로를 다른 파일이 다시 쓰는 경우(과제를 지우고 같은 이름으로 다시 만든 경우 등)를 가르기 위해
    /// 경로에 파일 크기·수정 시각을 붙인 키를 쓴다.
    /// </summary>
    private static string KeyOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? $"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}" : path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return path;
        }
    }

    /// <summary>모든 그림을 잊는다(과제를 바꾸거나 파일을 옮긴 뒤).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _generation++;
            _pages.Clear();
            _pageOrder.Clear();
            _crops.Clear();
            _previews.Clear();
            _previewOrder.Clear();
        }
    }

    /// <summary>줄인 크기의 쪽 회색조 이미지. 같은 쪽을 동시에 요청해도 한 번만 디코딩한다.</summary>
    public Task<GrayImage?> PageAsync(string path)
    {
        int generation;
        lock (_gate) generation = _generation;
        return PageAsync(path, KeyOf(path), generation);
    }

    private Task<GrayImage?> PageAsync(string path, string key, int generation)
    {
        lock (_gate)
        {
            // 비우기 전에 시작한 요청은 캐시에 넣지 않고 그대로 디코딩만 한다.
            if (generation != _generation) return Task.Run(() => Decode(path));
            if (_pages.TryGetValue(key, out var existing))
            {
                _pageOrder.Remove(key);
                _pageOrder.AddFirst(key);
                return existing;
            }
            var task = Task.Run(() => Decode(path));
            // 비운 뒤 다시 들어온 요청만 기억한다(진행 중이던 이전 세대 디코딩은 기억하지 않음).
            _pages[key] = task;
            _pageOrder.AddFirst(key);
            while (_pageOrder.Count > pageCapacity)
            {
                var old = _pageOrder.Last!.Value;
                _pageOrder.RemoveLast();
                _pages.Remove(old);
            }
            return task;
        }
    }

    /// <summary>이미 잘라 둔 칸 그림(없으면 false).</summary>
    public bool TryGetCrop(string path, NormalizedRect rect, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out BitmapSource? crop)
    {
        var key = KeyOf(path);
        lock (_gate) return _crops.TryGetValue((key, rect), out crop);
    }

    /// <summary>칸 그림. 처음이면 쪽을 디코딩해 자른다.</summary>
    public async Task<BitmapSource?> CropAsync(string path, NormalizedRect rect)
    {
        var key = KeyOf(path);
        int generation;
        lock (_gate)
        {
            if (_crops.TryGetValue((key, rect), out var cached)) return cached;
            generation = _generation;
        }
        var page = await PageAsync(path, key, generation).ConfigureAwait(false);
        if (page is null)
        {
            // 읽지 못한 쪽은 기억하지 않아 다음에 다시 시도한다.
            Forget(key);
            return null;
        }
        var crop = ToBitmap(FieldImageCropper.CropRect(page, rect));
        lock (_gate)
        {
            if (generation != _generation) return crop;
            if (_crops.Count >= cropCapacity) _crops.Clear();
            _crops[(key, rect)] = crop;
        }
        return crop;
    }

    /// <summary>쪽 전체 미리보기 그림.</summary>
    public async Task<BitmapSource?> PreviewAsync(string path)
    {
        var key = KeyOf(path);
        int generation;
        lock (_gate)
        {
            if (_previews.TryGetValue(key, out var cached)) return cached;
            generation = _generation;
        }
        var page = await PageAsync(path, key, generation).ConfigureAwait(false);
        if (page is null)
        {
            Forget(key);
            return null;
        }
        var preview = ToBitmap(page);
        lock (_gate)
        {
            if (generation == _generation && !_previews.ContainsKey(key))
            {
                _previews[key] = preview;
                _previewOrder.AddFirst(key);
                while (_previewOrder.Count > pageCapacity)
                {
                    _previews.Remove(_previewOrder.Last!.Value);
                    _previewOrder.RemoveLast();
                }
            }
        }
        return preview;
    }

    private void Forget(string key)
    {
        lock (_gate)
        {
            if (_pages.Remove(key)) _pageOrder.Remove(key);
        }
    }

    private GrayImage? Decode(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return FieldImageCropper.DecodeForDisplay(path, DecodeWidth);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    public static BitmapSource ToBitmap(GrayImage image)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Gray8, null, image.Pixels, image.Width);
        bitmap.Freeze();
        return bitmap;
    }
}
