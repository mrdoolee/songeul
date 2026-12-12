namespace Songeul.Infrastructure.Recognition;

/// <summary>8비트 회색조 이미지(0 검정 … 255 흰색, 행 우선).</summary>
public sealed class GrayImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public GrayImage(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (pixels.Length != width * height) throw new ArgumentException("픽셀 수가 크기와 맞지 않습니다.", nameof(pixels));
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public byte this[int x, int y] => Pixels[y * Width + x];

    public static GrayImage White(int width, int height)
        => new(width, height, Enumerable.Repeat((byte)255, width * height).ToArray());

    /// <summary>쌍선형 보간 리사이즈.</summary>
    public GrayImage Resize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var result = new byte[width * height];
        var sx = (double)Width / width;
        var sy = (double)Height / height;
        for (var y = 0; y < height; y++)
        {
            var fy = Math.Clamp((y + 0.5) * sy - 0.5, 0, Height - 1);
            int y0 = (int)fy, y1 = Math.Min(y0 + 1, Height - 1);
            var dy = fy - y0;
            for (var x = 0; x < width; x++)
            {
                var fx = Math.Clamp((x + 0.5) * sx - 0.5, 0, Width - 1);
                int x0 = (int)fx, x1 = Math.Min(x0 + 1, Width - 1);
                var dx = fx - x0;
                var top = this[x0, y0] * (1 - dx) + this[x1, y0] * dx;
                var bottom = this[x0, y1] * (1 - dx) + this[x1, y1] * dx;
                result[y * width + x] = (byte)Math.Round(top * (1 - dy) + bottom * dy);
            }
        }
        return new GrayImage(width, height, result);
    }

    public GrayImage Crop(int x, int y, int width, int height)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        width = Math.Clamp(width, 1, Width - x);
        height = Math.Clamp(height, 1, Height - y);
        var result = new byte[width * height];
        for (var row = 0; row < height; row++)
            Array.Copy(Pixels, (y + row) * Width + x, result, row * width, width);
        return new GrayImage(width, height, result);
    }
}
