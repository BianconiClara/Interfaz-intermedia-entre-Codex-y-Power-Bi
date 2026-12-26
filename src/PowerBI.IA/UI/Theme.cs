using System.Drawing.Drawing2D;

namespace PowerBI.IA.UI;

internal static class Theme
{
    public static readonly Color Background = ColorTranslator.FromHtml("#DFE3EF"), Ink = ColorTranslator.FromHtml("#171D30"), Muted = ColorTranslator.FromHtml("#4D5568"), Blue = ColorTranslator.FromHtml("#2541B2");
    public static readonly Color Navy = ColorTranslator.FromHtml("#16214A"), Purple = ColorTranslator.FromHtml("#5B3A9E"), Teal = ColorTranslator.FromHtml("#0F6B62");
    public static Label Text(string text, float size = 11, bool bold = false) => new() { Text = text, AutoSize = true, MaximumSize = new Size(850, 0), ForeColor = bold ? Ink : Muted, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular), Margin = new Padding(0, 5, 0, 10) };
    public static Button Button(string text, EventHandler click, bool primary = false)
    {
        var b = new RoundedButton { Text = text, AutoSize = true, MinimumSize = new Size(125, 52), Padding = new Padding(12, 6, 12, 6), BackColor = primary ? Blue : Color.White, ForeColor = primary ? Color.White : Ink, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 10, 0) };
        b.FlatAppearance.BorderColor = ColorTranslator.FromHtml("#E2E6EE"); b.FlatAppearance.MouseOverBackColor = primary ? ColorTranslator.FromHtml("#2F4FDB") : Background;
        b.Click += click; return b;
    }
    public static Label Section(string title, Color color) => new() { Text = title, AutoSize = false, Height = 42, ForeColor = Color.White, BackColor = color, Font = new Font("Segoe UI", 12, FontStyle.Bold), Padding = new Padding(14, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 12, 0, 8) };
    public static FlowLayoutPanel Stack() => new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(30), BackColor = Background };
    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 8), MaximumSize = new Size(1000, 0) }; row.Controls.AddRange(controls); return row;
    }
}

internal sealed class RoundedButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Background);
        var rectangle = new Rectangle(1, 1, Width - 3, Height - 3); int d = Math.Min(18, Height - 3);
        using var path = new GraphicsPath();
        path.AddArc(rectangle.Left, rectangle.Top, d, d, 180, 90); path.AddArc(rectangle.Right - d, rectangle.Top, d, d, 270, 90);
        path.AddArc(rectangle.Right - d, rectangle.Bottom - d, d, d, 0, 90); path.AddArc(rectangle.Left, rectangle.Bottom - d, d, d, 90, 90); path.CloseFigure();
        using var brush = new SolidBrush(Enabled ? BackColor : ColorTranslator.FromHtml("#E3E7EF")); e.Graphics.FillPath(brush, path);
        using var border = new Pen(FlatAppearance.BorderColor); e.Graphics.DrawPath(border, path);
        TextRenderer.DrawText(e.Graphics, Text, Font, rectangle, Enabled ? ForeColor : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(rectangle, -5, -5));
    }
}

internal sealed class Card : Panel
{
    public Card() { DoubleBuffered = true; BackColor = Color.White; Padding = new Padding(20); Margin = new Padding(0, 0, 16, 16); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(ColorTranslator.FromHtml("#E2E6EE"));
        var r = new Rectangle(0, 0, Width - 1, Height - 1); const int d = 14;
        using var path = new GraphicsPath(); path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90); path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90); path.CloseFigure(); e.Graphics.DrawPath(pen, path);
    }
}
