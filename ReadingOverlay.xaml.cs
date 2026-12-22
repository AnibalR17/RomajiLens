using System;
using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;

namespace RomajiLens;

public partial class ReadingOverlay : Window
{
    public ReadingOverlay() => InitializeComponent();
    private void Dismiss(object sender, RoutedEventArgs e) => Hide();

    internal void Present(Rectangle region, Reading? reading, string empty)
    {
        Heading.Text = reading?.Uncertain == true ? "Uncertain reading · Try zooming in" : "Hiragana & romaji";
        Breakdown.ItemsSource = reading?.Lines;
        Romanized.Text = reading?.Romaji ?? empty;
        Original.Text = reading?.Japanese ?? "";
        Original.Visibility = reading == null ? Visibility.Collapsed : Visibility.Visible;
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
