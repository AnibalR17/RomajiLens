using System;
using System.Drawing;
using System.Windows.Forms;

namespace RomajiLens;

internal sealed class RegionPicker : Form
{
    private Point? anchor;
    private Point end;
    public Rectangle RegionInPixels { get; private set; }

    public RegionPicker()
    {
        Text = "Romaji Lens — select region";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(15, 26, 22);
        Opacity = 0.48;
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        KeyPreview = true;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = SystemInformation.VirtualScreen;
        Activate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (anchor is { } start)
        {
            var box = Box(start, end);
            using var fill = new SolidBrush(Color.FromArgb(138, 208, 171));
            using var edge = new Pen(Color.White, 3);
            e.Graphics.FillRectangle(fill, box);
            e.Graphics.DrawRectangle(edge, box);
        }
        else
        {
            foreach (var screen in Screen.AllScreens)
            {
                var position = PointToClient(screen.WorkingArea.Location);
                var hint = new Rectangle(position.X, position.Y + 32, screen.WorkingArea.Width, 50);
                using var font = new Font("Segoe UI", 15, FontStyle.Bold);
                TextRenderer.DrawText(e.Graphics, "Drag to select text   ·   Esc to cancel", font, hint,
                    Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
        if (e.Button != MouseButtons.Left) return;
        anchor = end = e.Location;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (anchor is null) return;
        end = e.Location;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || anchor is not { } start) return;
        var area = Rectangle.Intersect(ClientRectangle, Box(start, e.Location));
        anchor = null;
        Capture = false;
        if (area.Width >= 12 && area.Height >= 12)
        {
            RegionInPixels = RectangleToScreen(area);
            DialogResult = DialogResult.OK;
        }
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
    }

    private static Rectangle Box(Point a, Point b) =>
        Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
}
