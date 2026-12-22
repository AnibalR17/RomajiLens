using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace RomajiLens;

internal sealed class SmallLineReader : IDisposable
{
    private const int ModelHeight = 48;
    private readonly InferenceSession session;
    private readonly string inputName;
    private readonly string[] alphabet;

    public SmallLineReader(string directory)
    {
        using var options = new SessionOptions
        {
            IntraOpNumThreads = 2,
            InterOpNumThreads = 1,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
        };
        session = new InferenceSession(Path.Combine(directory, "japanese.onnx"), options);
        inputName = session.InputMetadata.Keys.Single();
        alphabet = File.ReadAllLines(Path.Combine(directory, "japan_dict.txt")).Append(" ").ToArray();
    }

    public (string Text, double Confidence) Read(Bitmap image, out bool tiny)
    {
        using var line = ExtractLine(image);
        tiny = line is { Height: <= 12 };
        if (line is null) return ("", 0);
        var best = Recognize(line, 1, false);
        // Tiny glyphs can lose fine strokes or merge horizontally during resizing.
        // Retry with more horizontal space and a second pass that darkens thin strokes.
        if (line.Height <= 18 && best.Confidence < 0.985)
        {
            var wider = Recognize(line, 1.25, false);
            if (wider.Confidence > best.Confidence) best = wider;
            if (best.Confidence < 0.985)
            {
                var darker = Recognize(line, 1, true);
                // A missing kana can inflate the mean confidence of a shorter result.
                if (wider.Text == darker.Text && darker.Confidence >= Math.Max(0.8, best.Confidence - 0.06))
                    best = wider.Confidence > darker.Confidence ? wider : darker;
                else if (darker.Confidence > best.Confidence) best = darker;
            }
        }
        return best;
    }

    private (string Text, double Confidence) Recognize(Bitmap line, double stretch, bool darken)
    {
        int width = Math.Max(1, (int)Math.Ceiling(stretch * line.Width * ModelHeight / line.Height));
        if (width > 1920) return ("", 0);
        using var resized = new Bitmap(width, ModelHeight, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(resized))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(line, new Rectangle(0, 0, width, ModelHeight));
        }

        int inputWidth = Math.Max(320, width);
        var input = new DenseTensor<float>(new[] { 1, 3, ModelHeight, inputWidth });
        var pixels = Bytes(resized, out int stride);
        int plane = ModelHeight * inputWidth;
        var values = input.Buffer.Span;
        for (int y = 0; y < ModelHeight; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * inputWidth + x;
                float intensity = pixels[y * stride + 3 * x] / 255f;
                if (darken) intensity = 1 - MathF.Pow(1 - intensity, 0.65f);
                float ink = 2 * intensity - 1;
                values[i] = values[i + plane] = values[i + 2 * plane] = ink;
            }
        using var results = session.Run(new[] { NamedOnnxValue.CreateFromTensor(inputName, input) });
        var probabilities = results.First().AsTensor<float>();
        int classes = probabilities.Dimensions[2];
        if (classes != alphabet.Length + 1) throw new InvalidDataException("The Japanese OCR alphabet does not match its model.");
        var data = probabilities.ToDenseTensor().Buffer.Span;
        var text = new StringBuilder();
        int previous = 0, count = 0;
        double total = 0;
        for (int offset = 0; offset < data.Length; offset += classes)
        {
            int best = 0;
            for (int k = 1; k < classes; k++)
                if (data[offset + k] > data[offset + best]) best = k;
            if (best != 0 && best != previous)
            {
                text.Append(alphabet[best - 1]);
                total += data[offset + best];
                count++;
            }
            previous = best;
        }
        return (text.ToString().Trim(), count == 0 ? 0 : total / count);
    }

    private static Bitmap? ExtractLine(Bitmap image)
    {
        int w = image.Width, h = image.Height;
        if (w < 4 || h < 4 || h > 256 || (long)w * h > 600_000) return null;
        var pixels = Bytes(image, out int stride);
        var contrast = new byte[w * h];
        var histogram = new int[256];
        int inset = Math.Min(w, h) >= 12 ? 1 : 0;
        // Estimate the background along each column. The difference retains colored ink
        // even when its luminance is close to the surrounding background.
        for (int x = inset; x < w - inset; x++)
        {
            int top = inset * stride + 3 * x, bottom = (h - 1 - inset) * stride + 3 * x;
            for (int y = inset; y < h - inset; y++)
            {
                double fraction = (y - inset) / (double)(h - 1 - 2 * inset);
                int p = y * stride + 3 * x;
                double db = pixels[p] - (pixels[top] + (pixels[bottom] - pixels[top]) * fraction);
                double dg = pixels[p + 1] - (pixels[top + 1] + (pixels[bottom + 1] - pixels[top + 1]) * fraction);
                double dr = pixels[p + 2] - (pixels[top + 2] + (pixels[bottom + 2] - pixels[top + 2]) * fraction);
                byte value = (byte)Math.Clamp((int)Math.Round(Math.Sqrt(.21 * dr * dr + .72 * dg * dg + .07 * db * db)), 0, 255);
                contrast[y * w + x] = value;
                histogram[value]++;
            }
        }
        int peak = 255, seen = 0;
        int samples = Math.Max(3, w * h / 250);
        while (peak > 0 && (seen += histogram[peak]) < samples) peak--;
        if (peak < 8) return null;
        int threshold = Math.Max(5, peak / 5);
        int left = w, right = -1, topRow = h, bottomRow = -1, gap = 0;
        for (int y = 0; y < h; y++)
        {
            bool occupied = false;
            for (int x = inset; x < w - inset; x++)
            {
                if (contrast[y * w + x] < threshold) continue;
                occupied = true;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
            if (!occupied) { gap++; continue; }
            if (bottomRow >= 0 && gap >= 4) return null;  // Multiple lines use block OCR.
            gap = 0;
            topRow = Math.Min(topRow, y);
            bottomRow = y;
        }
        int height = bottomRow - topRow + 1;
        if (height < 4 || height > 160 || right < left) return null;
        int margin = Math.Max(1, height / 9);
        var line = new Bitmap(right - left + 1 + 2 * margin, height + 2 * margin, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(line)) g.Clear(Color.White);
        var bounds = new Rectangle(0, 0, line.Width, line.Height);
        var bits = line.LockBits(bounds, ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[(right - left + 1) * 3];
            for (int y = topRow; y <= bottomRow; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    int i = (x - left) * 3;
                    row[i] = row[i + 1] = row[i + 2] = (byte)(255 - Math.Min(255, contrast[y * w + x] * 255 / peak));
                }
                Marshal.Copy(row, 0, bits.Scan0 + (y - topRow + margin) * bits.Stride + margin * 3, row.Length);
            }
        }
        finally { line.UnlockBits(bits); }
        return line;
    }

    internal static byte[] Bytes(Bitmap bmp, out int stride)
    {
        var bits = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            stride = Math.Abs(bits.Stride);
            var copy = new byte[stride * bmp.Height];
            for (int y = 0; y < bmp.Height; y++) Marshal.Copy(bits.Scan0 + y * bits.Stride, copy, y * stride, stride);
            return copy;
        }
        finally { bmp.UnlockBits(bits); }
    }

    public void Dispose() => session.Dispose();
}
