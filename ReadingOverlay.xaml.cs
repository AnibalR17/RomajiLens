using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;

namespace RomajiLens;

public partial class ReadingOverlay : Window
{
    private readonly Action<string> openBrowser;
    private string? translationUrl;

    public ReadingOverlay() : this(url =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { }

    internal ReadingOverlay(Action<string> openBrowser)
    {
        this.openBrowser = openBrowser;
        InitializeComponent();
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Hide();

    private void TranslateText(object sender, MouseButtonEventArgs e) => Translate(sender, e);

    private void Translate(object sender, RoutedEventArgs e)
    {
        if (translationUrl != null) Open(translationUrl);
    }

    private void Open(string url)
    {
        try
        {
            openBrowser(url);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Heading.Text = "Couldn’t open your browser";
        }
    }

    private static bool IsKanji(int code) => code is
        >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or
        >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x2FA1F or
        >= 0x30000 and <= 0x3347F or 0x3007;

    private void SetLookupLinks(string? text)
    {
        Original.Inlines.Clear();
        translationUrl = null;
        TranslateButton.Visibility = Original.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        Romanized.Cursor = text == null ? null : System.Windows.Input.Cursors.Hand;
        Romanized.ToolTip = text == null ? null : TranslateButton.ToolTip;
        if (text == null) return;

        translationUrl = "https://translate.google.com/?sl=ja&tl=en&text=" +
            Uri.EscapeDataString(text) + "&op=translate";
        var pending = new StringBuilder();
        void FlushText()
        {
            if (pending.Length == 0) return;
            var phrase = new Hyperlink(new Run(pending.ToString()))
            {
                Foreground = Original.Foreground, TextDecorations = null, ToolTip = TranslateButton.ToolTip
            };
            phrase.Click += Translate;
            Original.Inlines.Add(phrase);
            pending.Clear();
        }

        // Keep supplementary kanji and any variation selector together in one link.
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string glyph = elements.GetTextElement();
            if (!IsKanji(char.ConvertToUtf32(glyph, 0)))
            {
                pending.Append(glyph);
                continue;
            }
            FlushText();
            var link = new Hyperlink(new Run(glyph))
            {
                Foreground = System.Windows.Media.Brushes.PaleGoldenrod,
                ToolTip = $"Click for the meaning of {glyph} on Google\nRight-click for its origin on Wiktionary"
            };
            link.Click += (_, _) => Open("https://www.google.com/search?q=" +
                Uri.EscapeDataString(glyph + " Japanese kanji meaning in English"));
            link.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                // Wiktionary indexes the base character without font variation selectors.
                string character = Rune.GetRuneAt(glyph, 0).ToString();
                Open("https://en.wiktionary.org/wiki/" + Uri.EscapeDataString(character) + "#Glyph_origin");
            };
            Original.Inlines.Add(link);
        }
        FlushText();
    }

    internal void Present(Rectangle region, Reading? reading, string empty)
    {
        Heading.Text = reading?.Uncertain == true ? "Uncertain reading · Try zooming in" : "Hiragana & romaji";
        Breakdown.ItemsSource = reading?.Lines;
        Romanized.Text = reading?.Romaji ?? empty;
        SetLookupLinks(reading?.Japanese);
        Scroll.ScrollToTop();
        var screen = Screen.FromRectangle(region).WorkingArea;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        // Move the hidden window onto the target monitor before measuring in its DPI.
        Move(handle, screen.Left, screen.Top);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Width = Math.Min(410, screen.Width / scale);
        Scroll.MaxHeight = Math.Max(32, Math.Min(235, screen.Height / scale - 85));
        UpdateLayout();
        Show();
        UpdateLayout();
        Desktop.GetWindowRect(handle, out var bounds);
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        int gap = (int)Math.Round(8 * scale);
        int top = region.Bottom + gap;
        if (top + height > screen.Bottom) top = region.Top - gap - height;
        Move(handle, Math.Clamp(region.Left, screen.Left, Math.Max(screen.Left, screen.Right - width)),
            Math.Clamp(top, screen.Top, Math.Max(screen.Top, screen.Bottom - height)));
    }

    private static void Move(IntPtr handle, int x, int y) =>
        Desktop.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015); // NOSIZE | NOZORDER | NOACTIVATE
}
