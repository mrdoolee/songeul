using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.Infrastructure.Recognition;

namespace Songeul.Infrastructure.Tests.Recognition;

/// <summary>테스트용 합성 이미지(WPF 렌더링). 실제 학생 자료를 쓰지 않는다.</summary>
public static class SyntheticText
{
    /// <summary>흰 바탕에 글자 한 줄을 그린 회색조 이미지.</summary>
    public static GrayImage Line(string text, string font = "Malgun Gothic", double size = 40)
        => RunSta(() =>
        {
            var ft = Format(text, font, size);
            int w = (int)Math.Ceiling(ft.Width) + 24, h = (int)Math.Ceiling(ft.Height) + 16;
            var visual = new DrawingVisual();
            using (var ctx = visual.RenderOpen())
            {
                ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                ctx.DrawText(ft, new Point(12, 8));
            }
            return ToGray(visual, w, h);
        });

    public static GrayImage Blank(int width, int height)
        => new(width, height, Enumerable.Repeat((byte)255, width * height).ToArray());

    /// <summary>
    /// A4 비율(1240×1754) 합성 학습지를 PNG로 저장한다. fields: (비율 사각형, 글자, 테두리 여부).
    /// </summary>
    public static void Page(string path, IEnumerable<(double X, double Y, double W, double H, string Text, bool Border)> fields, string font = "Malgun Gothic")
        => RunSta(() =>
        {
            const int W = 1240, H = 1754;
            var visual = new DrawingVisual();
            using (var ctx = visual.RenderOpen())
            {
                ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, W, H));
                foreach (var f in fields)
                {
                    var rect = new Rect(f.X * W, f.Y * H, f.W * W, f.H * H);
                    if (f.Border) ctx.DrawRectangle(null, new Pen(Brushes.Black, 3), rect);
                    if (f.Text.Length > 0)
                    {
                        var ft = Format(f.Text, font, rect.Height * 0.55);
                        ctx.DrawText(ft, new Point(rect.X + 12, rect.Y + (rect.Height - ft.Height) / 2));
                    }
                }
            }
            var bmp = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            BitmapEncoder encoder = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var file = File.Create(path);
            encoder.Save(file);
            return 0;
        });

    private static FormattedText Format(string text, string font, double size)
        => new(text, CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight, new Typeface(font), size, Brushes.Black, 1.0);

    private static GrayImage ToGray(Visual visual, int w, int h)
    {
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var gray = new FormatConvertedBitmap(bmp, PixelFormats.Gray8, null, 0);
        var pixels = new byte[w * h];
        gray.CopyPixels(pixels, w, 0);
        return new GrayImage(w, h, pixels);
    }

    private static T RunSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new InvalidOperationException("합성 이미지 생성 실패", error);
        return result;
    }
}
