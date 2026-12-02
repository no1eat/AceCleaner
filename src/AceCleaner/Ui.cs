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
    /// <summary>标签带底色：比页面底色略深，让选中书签白卡真正浮现（245 对 255 对比太弱）。</summary>
    public static readonly Color Strip      = Color.FromArgb(232, 236, 243);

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

    /// <summary>只有顶部两个角是圆角的路径（Tab 页签选中态用）。</summary>
    public static GraphicsPath RoundedTop(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        var d = radius * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;

        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddLine(r.Right, r.Y + radius, r.Right, r.Bottom);
        p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        p.AddLine(r.X, r.Bottom, r.X, r.Y + radius);
        p.CloseFigure();
        return p;
    }
}

/// <summary>
/// 圆角输入框：外层圆角白底描边 Panel + 内嵌无边框 TextBox。
/// 禁用时整体灰底，与 FlatActionButton 的禁用色一致。
/// </summary>
internal sealed class RoundedTextBox : Panel
{
    private readonly TextBox _box;

    public RoundedTextBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        Size = new Size(320, 30);
        Padding = new Padding(10, 5, 10, 4);
        BackColor = Theme.Surface;

        _box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Theme.TextStrong,
            BackColor = Theme.Surface,
        };
        Controls.Add(_box);
    }

    // new 而非 override：内嵌 TextBox 保证非空，规避基类可空标注不匹配
    public new string Text
    {
        get => _box.Text;
        set => _box.Text = value ?? "";
    }

    /// <summary>暴露内嵌 TextBox（需要焦点/选中时）。</summary>
    public TextBox InnerBox => _box;

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        _box.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Rounded(rect, 6);

        var fill = Enabled ? Theme.Surface : Color.FromArgb(241, 245, 249);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);

        // 内嵌 TextBox 背景色随状态同步，避免露出白色方块
        _box.BackColor = fill;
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

        // 左侧强调条：圆角小药丸，缩进避开卡片圆角，不再直顶边缘
        g.SetClip(path);
        using (var barPath = Theme.Rounded(new Rectangle(0, 16, 4, Height - 32), 2))
        using (var bar = new SolidBrush(_accent))
            g.FillPath(bar, barPath);
        g.ResetClip();

        using var valueFont = new Font("Segoe UI Semibold", 20F, FontStyle.Bold, GraphicsUnit.Point);
        using var captionFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);

        // 实测文字尺寸再布局：PerMonitorV2 高 DPI 下 20pt 像素高度远超 30px，
        // 写死矩形高度会把文字上半截裁掉
        const int gap = 2;
        var valueSize = TextRenderer.MeasureText(g, _value, valueFont,
            new Size(Width - 24, 0), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        var captionSize = TextRenderer.MeasureText(g, _caption, captionFont,
            new Size(Width - 24, 0), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        var blockH = valueSize.Height + gap + captionSize.Height;
        var top = Math.Max(4, (Height - blockH) / 2);

        var valueRect = new Rectangle(16, top, Width - 24, valueSize.Height);
        TextRenderer.DrawText(g, _value, valueFont, valueRect, Theme.TextStrong,
            TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        var captionRect = new Rectangle(16, top + valueSize.Height + gap, Width - 24, captionSize.Height);
        TextRenderer.DrawText(g, _caption, captionFont, captionRect, Theme.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis);
    }
}

/// <summary>
/// 主题化数据表格。
/// 不再用 ListView + OwnerDraw：系统的 hover 热跟踪只让局部区域失效重绘，
/// 会出现「只有第一列有内容、其余列空白，切换页签才恢复」的残缺绘制。
/// DataGridView 的样式全部走 CellStyle，列头 / 隔行 / 选中态都由控件自己管理，没有这个问题。
/// </summary>
internal sealed class ThemedGrid : DataGridView
{
    public ThemedGrid()
    {
        DoubleBuffered = true;
        BorderStyle = BorderStyle.None;
        BackgroundColor = Color.White;
        GridColor = Color.FromArgb(241, 245, 249);
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;

        // 必须关掉系统视觉样式，否则 Win11 主题会覆盖自定义列头底色
        EnableHeadersVisualStyles = false;

        RowHeadersVisible = false;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        AllowUserToOrderColumns = false;
        RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;

        ReadOnly = true;
        MultiSelect = true;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        EditMode = DataGridViewEditMode.EditProgrammatically;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        ShowCellToolTips = true;

        ColumnHeadersHeight = 34;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        RowTemplate.Height = 28;

        var gridFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(248, 250, 252),
            ForeColor = Color.FromArgb(100, 116, 139),
            SelectionBackColor = Color.FromArgb(248, 250, 252),
            SelectionForeColor = Color.FromArgb(100, 116, 139),
            Font = gridFont,
            Padding = new Padding(10, 0, 4, 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            WrapMode = DataGridViewTriState.False,
        };

        DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.White,
            ForeColor = Color.FromArgb(51, 65, 85),
            SelectionBackColor = Color.FromArgb(219, 234, 254),
            SelectionForeColor = Color.FromArgb(30, 64, 175),
            Font = gridFont,
            Padding = new Padding(10, 0, 4, 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            WrapMode = DataGridViewTriState.False,
        };

        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(250, 251, 253),
            ForeColor = Color.FromArgb(51, 65, 85),
            SelectionBackColor = Color.FromArgb(219, 234, 254),
            SelectionForeColor = Color.FromArgb(30, 64, 175),
        };
    }

    /// <summary>添加一列；fillLast 让最后一列自适应填满剩余宽度，避免右侧出现空白断层。</summary>
    public void AddColumn(string header, int width, bool fillLast)
    {
        var col = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            Width = width,
            MinimumWidth = 60,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            ReadOnly = true,
            Resizable = DataGridViewTriState.True,
        };

        if (fillLast)
        {
            col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            col.MinimumWidth = 180;
        }

        Columns.Add(col);
    }

    /// <summary>批量填充。一次 SuspendLayout，避免逐行重排导致的闪烁与卡顿。</summary>
    public void Fill(IEnumerable<(string[] Cells, Color? ForeColor)> rows)
    {
        SuspendLayout();
        try
        {
            Rows.Clear();

            foreach (var (cells, foreColor) in rows)
            {
                var index = Rows.Add(cells);
                if (foreColor is not null)
                    Rows[index].DefaultCellStyle.ForeColor = foreColor.Value;
            }

            ClearSelection();
        }
        finally
        {
            ResumeLayout();
        }
    }
}

/// <summary>
/// 主题化 TabControl：标签带完全自绘（底色 + 选中卡片 + 文字）。
/// 不依赖 OwnerDraw/DrawItem —— TabControl.BackColor 对原生控件无效，
/// DrawItem 的触发时序也不可靠。在 WM_PAINT 后统一覆盖绘制，系统渲染被完全遮盖。
/// 选中项是四角全圆的白色书签卡片，未选中项隐形融入灰底。
/// </summary>
internal sealed class AceTabControl : TabControl
{
    private const int WmPaint = 0x000F;

    private Font? _regFont;
    private Font? _boldFont;

    public AceTabControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        ItemSize = new Size(118, 34);
        Padding = new Point(14, 6);

        // 切换页签时系统未必重绘整条标签带，主动失效一次，避免旧选中白卡残留
        SelectedIndexChanged += (_, _) => Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _regFont?.Dispose();
        _boldFont?.Dispose();
        _regFont = null;
        _boldFont = null;
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (m.Msg != WmPaint || TabPages.Count == 0 || Width <= 0) return;

        try
        {
            // 复制一份而不是直接引用 Control.Font：_regFont 会被 Dispose，
            // 若指向共享实例会让控件持有已销毁的字体对象
            _regFont ??= new Font(Font.FontFamily, Font.Size, Font.Style, GraphicsUnit.Point);
            _boldFont ??= new Font(Font, FontStyle.Bold);

            using var g = CreateGraphics();
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var lastRect = GetTabRect(TabPages.Count - 1);
            var bandH = lastRect.Bottom + 2;

            // 1) 整条标签带统一底色（略深的灰，系统画的盒状页签被完全覆盖）
            using (var bg = new SolidBrush(Theme.Strip))
                g.FillRectangle(bg, 0, 0, Width, bandH);

            // 2) 选中书签：四角全圆白色卡片 + 细描边，从灰底上浮现
            var sel = SelectedIndex;
            if (sel >= 0)
            {
                var rect = GetTabRect(sel);
                var card = new Rectangle(rect.X + 3, rect.Y + 3, rect.Width - 6, rect.Height - 5);
                using var path = Theme.Rounded(card, 10);
                using (var fill = new SolidBrush(Theme.Surface)) g.FillPath(fill, path);
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);
            }

            // 3) 页签文字：选中加粗深色，未选中灰色
            for (var i = 0; i < TabPages.Count; i++)
            {
                var rect = GetTabRect(i);
                var selected = i == sel;
                TextRenderer.DrawText(g, TabPages[i].Text, selected ? _boldFont : _regFont, rect,
                    selected ? Theme.TextStrong : Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine);
            }
        }
        catch
        {
            // 绘制失败不影响功能
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _regFont?.Dispose();
            _boldFont?.Dispose();
        }
        base.Dispose(disposing);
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
            // 悬停底色必须是「原色兑大量白」的极浅色调。
            // 之前写成 Tint(FillColor, 0.90f)（只提亮 10%），深灰底配同色文字，
            // 文字会直接消失在背景里。
            fill = _pressed ? Tint(FillColor, 0.20f)
                 : _hover ? Tint(FillColor, 0.10f)
                 : Theme.Surface;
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
