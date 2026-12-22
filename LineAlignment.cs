using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;

namespace RomajiLens;

internal static class LineAlignment
{
    // Estimate the long axis of the ink on a thumbnail, then resample the original once.
    internal static Bitmap? TryAlign(Bitmap image)
    {
        double sampleScale = Math.Min(1, 480.0 / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)Math.Round(image.Width * sampleScale));
        int h = Math.Max(1, (int)Math.Round(image.Height * sampleScale));
        if (Math.Min(w, h) < 5) return null;
        using var sample = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(sample))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
        }

        var border = new List<Color>();
        for (int i = 0; i < 20; i++)
        {
            int x = 1 + i * (w - 3) / 19, y = 1 + i * (h - 3) / 19;
            border.Add(sample.GetPixel(x, 1));
            border.Add(sample.GetPixel(x, h - 2));
            border.Add(sample.GetPixel(1, y));
            border.Add(sample.GetPixel(w - 2, y));
        }
        var bg = border.OrderBy(c => c.GetBrightness()).ElementAt(border.Count / 2);
        int Difference(Color c) => Math.Max(Math.Abs(c.R - bg.R),
            Math.Max(Math.Abs(c.G - bg.G), Math.Abs(c.B - bg.B)));
        int threshold = Math.Max(18, 2 * border.Select(Difference).Order().ElementAt(3 * border.Count / 4));
        var pixels = SmallLineReader.Bytes(sample, out int stride);
        var ink = new List<PointF>();
        double sx = 0, sy = 0, xx = 0, yy = 0, xy = 0;
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int index = y * stride + 3 * x;
                if (Math.Abs(pixels[index] - bg.B) <= threshold &&
                    Math.Abs(pixels[index + 1] - bg.G) <= threshold &&
                    Math.Abs(pixels[index + 2] - bg.R) <= threshold) continue;
                float px = (x + 0.5f) * image.Width / w, py = (y + 0.5f) * image.Height / h;
                ink.Add(new PointF(px, py));
                sx += px; sy += py; xx += (double)px * px; yy += (double)py * py; xy += (double)px * py;
            }
        int n = ink.Count;
        if (n < 20 || n > w * h * 0.65) return null;
        xx -= sx * sx / n; yy -= sy * sy / n; xy -= sx * sy / n;
        double spread = Math.Sqrt((xx - yy) * (xx - yy) + 4 * xy * xy);
        if (xx + yy + spread < 9 * (xx + yy - spread)) return null;

        double angle = 0.5 * Math.Atan2(2 * xy, xx - yy);
        if (Math.Abs(angle) < Math.PI / 120 && image.Height <= 256) return null;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double left = double.MaxValue, right = double.MinValue, top = double.MaxValue, bottom = double.MinValue;
        foreach (var p in ink)
        {
            double u = p.X * cos + p.Y * sin, v = -p.X * sin + p.Y * cos;
            left = Math.Min(left, u); right = Math.Max(right, u);
            top = Math.Min(top, v); bottom = Math.Max(bottom, v);
        }
        double height = bottom - top + 1;
        double pad = Math.Max(3 / sampleScale, height * 0.16);
        double width = right - left + 1 + 2 * pad;
        height += 2 * pad;
        double scale = Math.Min(1, Math.Min(1800 / width, 190 / height));
        var line = new Bitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(line);
        graphics.Clear(bg);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var transform = new Matrix((float)(scale * cos), (float)(-scale * sin),
            (float)(scale * sin), (float)(scale * cos), (float)((pad - left) * scale), (float)((pad - top) * scale));
        graphics.Transform = transform;
        graphics.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height),
            0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
        return line;
    }
}
