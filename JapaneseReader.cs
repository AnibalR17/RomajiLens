using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Lucene.Net.Analysis.Ja;
using Lucene.Net.Analysis.Ja.TokenAttributes;
using Lucene.Net.Analysis.Ja.Util;
using Lucene.Net.Analysis.TokenAttributes;
using Tesseract;

namespace RomajiLens;

internal record KanaCell(string Hiragana, string Latin);
internal record Reading(string Japanese, string Romaji, KanaCell[][] Lines, bool Uncertain);

internal sealed class JapaneseReader : IDisposable
{
    private const string JapaneseChar = @"[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}々]";
    private static readonly Regex Japanese = new(JapaneseChar);
    private static readonly Regex OcrSpaces = new("(?<=" + JapaneseChar + @")[ \t]+(?=" + JapaneseChar + ")");
    private TesseractEngine? engine;
    private SmallLineReader? smallReader;

    public static Bitmap Capture(Rectangle region)
    {
        if ((long)region.Width * region.Height > 32_000_000)
            throw new InvalidOperationException("The region is too large. Select a smaller block of text.");
        var image = new Bitmap(region.Width, region.Height, PixelFormat.Format24bppRgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.CopyFromScreen(region.Location, Point.Empty, region.Size, CopyPixelOperation.SourceCopy);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    public Reading? Recognize(Bitmap image)
    {
        var data = Path.Combine(AppContext.BaseDirectory, "tessdata");
        if (!File.Exists(Path.Combine(data, "jpn.traineddata")))
            throw new InvalidOperationException("The Japanese OCR model is missing. Restore tessdata/jpn.traineddata beside the app.");
        string candidate = "";
        double confidence = 0;
        if (File.Exists(Path.Combine(data, "japanese.onnx")))
        {
            smallReader ??= new SmallLineReader(data);
            using var aligned = LineAlignment.TryAlign(image);
            var line = aligned ?? image;
            (candidate, confidence) = smallReader.Read(line, out bool tiny);
            if (!Japanese.IsMatch(candidate)) confidence = 0;
            // The baseline gives an axis, but its reading direction can be reversed.
            if ((aligned is not null || confidence < 0.92) && line.Height <= 256 &&
                (long)line.Width * line.Height <= 600_000)
            {
                using var reverse = (Bitmap)line.Clone();
                reverse.RotateFlip(RotateFlipType.Rotate180FlipNone);
                var other = smallReader.Read(reverse, out _);
                if (Japanese.IsMatch(other.Text) && other.Confidence > confidence)
                    (candidate, confidence) = other;
            }
            candidate = OcrSpaces.Replace(candidate, "");
            if (confidence >= 0.97) return Describe(candidate);
            if ((tiny || aligned is not null) && confidence >= 0.65) return Describe(candidate, true);
        }
        engine ??= new TesseractEngine(data, "jpn", EngineMode.LstmOnly);

        // Enlarge small screen text and give tightly cropped glyphs a margin.
        double scale = Math.Min(2.0, 3600.0 / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)Math.Round(image.Width * scale));
        int h = Math.Max(1, (int)Math.Round(image.Height * scale));
        using var padded = new Bitmap(w + 24, h + 24, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(padded))
        {
            // Use the median border sample so a single glyph in a corner cannot set the polarity.
            var border = Enumerable.Range(0, 9)
                .SelectMany(i => new[] { image.GetPixel(i * (image.Width - 1) / 8, 0),
                    image.GetPixel(i * (image.Width - 1) / 8, image.Height - 1) })
                .OrderBy(color => color.GetBrightness()).ToArray();
            var background = border[border.Length / 2];
            using var attributes = new ImageAttributes();
            if (background.GetBrightness() < 0.5f)
            {
                attributes.SetColorMatrix(new ColorMatrix { Matrix00 = -1, Matrix11 = -1, Matrix22 = -1,
                    Matrix40 = 1, Matrix41 = 1, Matrix42 = 1 });
                background = Color.FromArgb(255 - background.R, 255 - background.G, 255 - background.B);
            }
            graphics.Clear(background);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image, new Rectangle(12, 12, w, h), 0, 0, image.Width, image.Height,
                GraphicsUnit.Pixel, attributes);
        }
        using var stream = new MemoryStream();
        padded.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        using var pix = Pix.LoadFromMemory(stream.ToArray());
        using var page = engine.Process(pix, PageSegMode.SingleBlock);
        var lines = page.GetText().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => OcrSpaces.Replace(line, "")).ToArray();
        bool hasText = lines.Any(line => Japanese.IsMatch(line));
        double blockConfidence = page.GetMeanConfidence();
        bool disagree = confidence > 0 && lines.Length == 1 && lines[0] != candidate;
        if (confidence >= 0.65 && (!hasText || (disagree && blockConfidence < confidence - 0.14)))
            return Describe(candidate, true);
        if (!hasText) return null;
        return Describe(string.Join("\n", lines),
            disagree || (confidence == 0 && blockConfidence < 0.65));
    }

    internal static Reading Describe(string text, bool uncertain = false)
    {
        var lines = new List<KanaCell[]>();
        var words = new List<string>();
        foreach (string line in text.Split('\n'))
        {
            var cells = new List<KanaCell>();
            words.Add(Romanize(line, cells));
            lines.Add(cells.ToArray());
        }
        return new Reading(text, string.Join("\n", words), lines.ToArray(), uncertain);
    }

    private static string Romanize(string line, List<KanaCell> cells)
    {
        using var tokenizer = new JapaneseTokenizer(new StringReader(line.Normalize(NormalizationForm.FormKC)),
            null, false, JapaneseTokenizerMode.NORMAL);
        var term = tokenizer.AddAttribute<ICharTermAttribute>();
        var reading = tokenizer.AddAttribute<IReadingAttribute>();
        var result = new StringBuilder();
        tokenizer.Reset();
        while (tokenizer.IncrementToken())
        {
            var surface = term.ToString()!;
            if (string.IsNullOrWhiteSpace(surface)) continue;
            var kana = reading.GetPronunciation();
            if (string.IsNullOrEmpty(kana)) kana = reading.GetReading();
            if (string.IsNullOrEmpty(kana))
                kana = string.Concat(surface.Select(c => c is >= 'ぁ' and <= 'ゖ' ? (char)(c + 0x60) : c));

            var word = KanaToLatin(kana);
            var spelling = reading.GetReading();
            if (string.IsNullOrEmpty(spelling)) spelling = kana;
            if (surface.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー'))
                spelling = string.Concat(surface.Select(c => c == 'ー' ? c : (char)(c + 0x60)));
            AddCells(cells, spelling, kana);
            bool closing = "。、，,.!?！？:;」』）)]".Contains(surface[0]);
            if (result.Length > 0 && !closing && !"「『（([".Contains(result[^1])) result.Append(' ');
            result.Append(word);
        }
        tokenizer.End();
        return result.ToString();
    }

    private static void AddCells(List<KanaCell> cells, string spelling, string pronunciation)
    {
        for (int i = 0; i < spelling.Length; i++)
        {
            char c = spelling[i];
            if (char.IsSurrogatePair(spelling, i))
            {
                cells.Add(new KanaCell(spelling.Substring(i++, 2), ""));
                continue;
            }
            string symbol = (c is >= 'ァ' and <= 'ヶ' ? (char)(c - 0x60) : c).ToString();
            if (c == 'ー')
            {
                string previous = cells.LastOrDefault()?.Latin ?? "";
                cells.Add(new KanaCell(symbol, previous.LastOrDefault() switch
                    { 'a' => "a", 'i' => "i", 'u' => "u", 'e' => "e", 'o' => "o", _ => "–" }));
                continue;
            }
            if (c is < 'ァ' or > 'ヶ')
            {
                cells.Add(new KanaCell(symbol, ""));
                continue;
            }
            char next = i + 1 < spelling.Length ? spelling[i + 1] : '\0';
            if (c == 'ッ')
            {
                string following = next == '\0' ? "" : KanaToLatin(next.ToString());
                string consonant = following.StartsWith("ch", StringComparison.Ordinal) ? "t" :
                    following.Length > 0 && "bcdfghjklmnpqrstvwxyz".Contains(following[0]) ? following[..1] : "·";
                cells.Add(new KanaCell(symbol, consonant));
                continue;
            }
            if ("ャュョァィゥェォヮ".Contains(next))
            {
                var pair = KanaToLatin(spelling.Substring(i, 2));
                int split = pair.Length - (pair.Length >= 2 && pair[^2] == 'y' ? 2 : 1);
                if (split > 0)
                {
                    cells.Add(new KanaCell(symbol, pair[..split]));
                    cells.Add(new KanaCell(((char)(next - 0x60)).ToString(), pair[split..]));
                    i++;
                    continue;
                }
            }
            string latin = c switch
            {
                'ハ' when pronunciation.EndsWith('ワ') && i == spelling.Length - 1 => "wa",
                'ヘ' when pronunciation == "エ" => "e",
                'ヲ' => "o",
                _ => KanaToLatin(c.ToString())
            };
            cells.Add(new KanaCell(symbol, latin));
        }
    }

    private static string KanaToLatin(string kana)
    {
        // The dictionary's pronunciation uses ー for long vowels, even in kanji words.
        var parts = kana.Split('ー');
        var result = new StringBuilder(ToStringUtil.GetRomanization(parts[0]));
        foreach (var part in parts.Skip(1))
        {
            if (result.Length > 0)
                result[^1] = result[^1] switch { 'a' => 'ā', 'i' => 'ī', 'u' => 'ū', 'e' => 'ē', 'o' => 'ō', var c => c };
            result.Append(ToStringUtil.GetRomanization(part));
        }
        return result.ToString();
    }

    public void Dispose()
    {
        smallReader?.Dispose();
        engine?.Dispose();
    }
}
