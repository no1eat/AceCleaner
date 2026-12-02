using System.Drawing.Drawing2D;

namespace AceCleaner;

/// <summary>自绘控件集合，让界面看起来像正式软件而不是脚本壳。</summary>
internal static class Theme
{
    public static readonly Color Page       = Color.FromArgb(245, 246, 248);
    public static readonly Color Surface    = Color.White;
    public static readonly Color Border     = Color.FromArgb(226, 232, 240);
    public static readonly Color TextStrong = Color.FromArgb(15, 23, 42);
    public static readonly Color TextMuted  = Color.FromArgb(100, 116, 139);
    public static readonly Color Primary    = Color.FromArgb(37, 99, 235);
    public static readonly Color PrimaryHot = Color.FromArgb(29, 78, 216);
    public static readonly Color Danger     = Color.FromArgb(220, 38, 38);
    public static readonly Color DangerHot  = Color.FromArgb(185, 28, 28);
    public static readonly Color Success    = Color.FromArgb(22, 163, 74);

    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        if (radius <= 0)
        {
            p.AddRectangle(r);
            return p;
        }

        var d = radius * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;

        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>统计卡片：左侧色条 + 大数字 + 说明文字。</summary>
internal sealed class StatCard : Control
{
    private string _caption = "";
    private string _value = "—";
    private Color _accent = Theme.Primary;

    public string Caption
    {
        get => _caption;
        set { _caption = value; Invalidate(); }
    }

    public string Value
    {
        get => _value;
        set { _value = value; Invalidate(); }
    }

    public Color Accent
    {
        get => _accent;
        set { _accent = value; Invalidate(); }
    }

    public StatCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Rounded(rect, 10);
        using (var bg = new SolidBrush(Theme.Surface)) g.FillPath(bg, path);
        using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);

        // 左侧强调条（限制在圆角内部）
        g.SetClip(path);
        using (var bar = new SolidBrush(_accent))
            g.FillRectangle(bar, new Rectangle(0, 14, 3, Height - 28));
        g.ResetClip();

        using var valueFont = new Font("Segoe UI Semibold", 20F, FontStyle.Bold, GraphicsUnit.Point);
        using var captionFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);

        var valueRect = new Rectangle(16, 12, Width - 24, 34);
        TextRenderer.DrawText(g, _value, valueFont, valueRect, Theme.TextStrong,
            TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        var captionRect = new Rectangle(16, 48, Width - 24, Height - 54);
        TextRenderer.DrawText(g, _caption, captionFont, captionRect, Theme.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }
}

/// <summary>圆角实心按钮，支持主色/危险色两套配色。</summary>
internal sealed class FlatActionButton : Button
{
    private bool _hover;
    private bool _pressed;

    public Color FillColor { get; set; } = Theme.Primary;
    public Color HoverColor { get; set; } = Theme.PrimaryHot;
    public bool Outline { get; set; }

    public FlatActionButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Transparent;
        ForeColor = Color.White;
        Cursor = Cursors.Hand;
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        Size = new Size(110, 34);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Rounded(rect, 6);

        Color fill;
        Color text;

        if (!Enabled)
        {
            fill = Color.FromArgb(241, 245, 249);
            text = Color.FromArgb(148, 163, 184);
        }
        else if (Outline)
        {
            fill = _hover ? Tint(FillColor, 0.90f) : Theme.Surface;
            text = FillColor;
        }
        else
        {
            fill = _pressed ? ControlPaint.Dark(HoverColor, 0.08f)
                 : _hover ? HoverColor : FillColor;
            text = Color.White;
        }

        using (var b = new SolidBrush(fill)) g.FillPath(b, path);

        if (Outline)
        {
            using var pen = new Pen(Enabled ? Tint(FillColor, 0.65f) : Theme.Border);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, rect, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    /// <summary>把颜色向白色靠拢，用于 outline 按钮的边框与悬停底色。</summary>
    private static Color Tint(Color c, float keep)
    {
        var k = Math.Clamp(keep, 0f, 1f);
        return Color.FromArgb(
            (int)(c.R * k + 255 * (1 - k)),
            (int)(c.G * k + 255 * (1 - k)),
            (int)(c.B * k + 255 * (1 - k)));
    }
}

/// <summary>顶栏上的小徽标（管理员 / 版本号）。</summary>
internal sealed class PillLabel : Control
{
    public Color PillColor { get; set; } = Theme.Success;

    public PillLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
        ForeColor = Color.White;
        Size = new Size(86, 22);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Rounded(rect, Height / 2);
        using var b = new SolidBrush(PillColor);
        g.FillPath(b, path);

        TextRenderer.DrawText(g, Text, Font, rect, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}
