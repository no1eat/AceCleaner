using AceCleaner.Core;

namespace AceCleaner;

public sealed class MainForm : Form
{
    private readonly CleanupEngine _engine = new();
    private ScanReport? _lastReport;
    private bool _busy;

    // ── 顶栏 ──
    private readonly Panel _header = new();
    private readonly PictureBox _logo = new();
    private readonly Label _lblTitle = new();
    private readonly Label _lblSubtitle = new();
    private readonly PillLabel _pillVersion = new();
    private readonly PillLabel _pillAdmin = new();

    // ── 统计卡片 ──
    private readonly TableLayoutPanel _cards = new();
    private readonly StatCard _cardService = new();
    private readonly StatCard _cardProcess = new();
    private readonly StatCard _cardFile = new();
    private readonly StatCard _cardSize = new();

    // ── 主体 ──
    private readonly AceTabControl _tabs = new();
    private readonly ThemedGrid _gridProcess = new();
    private readonly ThemedGrid _gridService = new();
    private readonly ThemedGrid _gridFiles = new();
    private readonly RichTextBox _logBox = new();
    private readonly Panel _logPanel = new();
    private readonly Label _logTitle = new();

    // ── 底栏 ──
    private readonly Panel _footer = new();
    private readonly FlowLayoutPanel _actions = new();
    private readonly CheckBox _chkDeep = new();
    private readonly CheckBox _chkKernel = new();
    private readonly Label _lblDriver = new();
    private readonly RoundedTextBox _txtDriver = new();

    private readonly FlatActionButton _btnRescan = new();
    private readonly FlatActionButton _btnKillOnly = new();
    private readonly FlatActionButton _btnFilesOnly = new();
    private readonly FlatActionButton _btnRestore = new();
    private readonly FlatActionButton _btnDiagnose = new();
    private readonly FlatActionButton _btnOpenLog = new();
    private readonly FlatActionButton _btnDeep = new();
    private readonly FlatActionButton _btnClean = new();

    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _statusText = new();
    private readonly ToolStripStatusLabel _statusTime = new();

    public MainForm()
    {
        Text = "AceCleaner";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1060, 700);
        Size = new Size(1240, 820);
        BackColor = Theme.Page;
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        DoubleBuffered = true;

        try
        {
            var icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            if (icon is not null) Icon = icon;
        }
        catch { /* 图标缺失不影响运行 */ }

        BuildUi();

        Log.OnLog += AppendLogThreadSafe;
        FormClosing += (_, _) => Log.OnLog -= AppendLogThreadSafe;
        Shown += async (_, _) => await ScanAsync();
    }

    // ══════════════════════════════ UI ══════════════════════════════

    private void BuildUi()
    {
        BuildHeader();
        BuildCards();
        BuildBody();
        BuildLog();
        BuildFooter();
        BuildStatus();

        // Dock 顺序：后添加者先占位
        Controls.Add(_tabs);
        Controls.Add(_logPanel);
        Controls.Add(_footer);
        Controls.Add(_cards);
        Controls.Add(_header);
        Controls.Add(_status);
    }

    private void BuildHeader()
    {
        _header.Dock = DockStyle.Top;
        _header.Height = 74;
        _header.BackColor = Theme.Surface;
        _header.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };

        _logo.Location = new Point(20, 17);
        _logo.Size = new Size(40, 40);
        _logo.SizeMode = PictureBoxSizeMode.Zoom;
        _logo.BackColor = Color.Transparent;
        try
        {
            var ico = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            if (ico is not null) _logo.Image = ico.ToBitmap();
        }
        catch { /* ignore */ }

        _lblTitle.Text = "AceCleaner";
        _lblTitle.Font = new Font("Segoe UI Semibold", 15F, FontStyle.Bold, GraphicsUnit.Point);
        _lblTitle.ForeColor = Theme.TextStrong;
        _lblTitle.AutoSize = true;
        _lblTitle.Location = new Point(70, 12);
        _lblTitle.BackColor = Color.Transparent;

        _lblSubtitle.Text = "腾讯 ACE 反作弊 · 进程终止与残留清理";
        _lblSubtitle.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
        _lblSubtitle.ForeColor = Theme.TextMuted;
        _lblSubtitle.AutoSize = true;
        _lblSubtitle.Location = new Point(72, 42);
        _lblSubtitle.BackColor = Color.Transparent;

        _pillVersion.Text = "v0.1.2";
        _pillVersion.PillColor = Color.FromArgb(71, 85, 105);
        _pillVersion.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        _pillAdmin.Text = ElevationHelper.IsAdministrator() ? "管理员" : "受限";
        _pillAdmin.PillColor = ElevationHelper.IsAdministrator() ? Theme.Success : Theme.Danger;
        _pillAdmin.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        _header.Controls.AddRange(new Control[] { _logo, _lblTitle, _lblSubtitle, _pillVersion, _pillAdmin });

        _header.Resize += (_, _) =>
        {
            _pillAdmin.Location = new Point(_header.Width - _pillAdmin.Width - 20, 26);
            _pillVersion.Location = new Point(_pillAdmin.Left - _pillVersion.Width - 8, 26);
        };
    }

    private void BuildCards()
    {
        _cards.Dock = DockStyle.Top;
        _cards.Height = 112;
        _cards.BackColor = Theme.Page;
        _cards.Padding = new Padding(12, 12, 12, 8);
        _cards.ColumnCount = 4;
        _cards.RowCount = 1;

        for (var i = 0; i < 4; i++)
            _cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));

        _cardService.Caption = "ACE 服务 / 驱动";
        _cardService.Accent = Theme.Primary;
        _cardProcess.Caption = "运行中的进程";
        _cardProcess.Accent = Theme.Danger;
        _cardFile.Caption = "文件落点";
        _cardFile.Accent = Color.FromArgb(234, 88, 12);
        _cardSize.Caption = "占用空间";
        _cardSize.Accent = Theme.Success;

        foreach (var c in new[] { _cardService, _cardProcess, _cardFile, _cardSize })
        {
            c.Dock = DockStyle.Fill;
            c.Margin = new Padding(6, 0, 6, 0);
        }

        _cards.Controls.Add(_cardService, 0, 0);
        _cards.Controls.Add(_cardProcess, 1, 0);
        _cards.Controls.Add(_cardFile, 2, 0);
        _cards.Controls.Add(_cardSize, 3, 0);
    }

    private void BuildBody()
    {
        _tabs.Dock = DockStyle.Fill;
        _tabs.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        // TabControl 默认 BackColor 是白色：Page 灰色的未选中页签衬在白底上
        // 就像一排带边框的按钮。统一底色后未选中页签隐形，选中白卡自然浮现。
        _tabs.BackColor = Theme.Page;

        _tabs.TabPages.Add(MakePage("进程", _gridProcess, new[]
        {
            ("PID", 70, false), ("父 PID", 70, false), ("进程名", 220, false),
            ("保护级别", 150, false), ("映像路径", 520, true),
        }));

        _tabs.TabPages.Add(MakePage("服务 / 驱动", _gridService, new[]
        {
            ("服务名", 230, false), ("类型", 100, false), ("启动", 90, false),
            ("显示名", 210, false), ("ImagePath", 460, true),
        }));

        _tabs.TabPages.Add(MakePage("文件落点", _gridFiles, new[]
        {
            ("来源", 90, false), ("类型", 70, false), ("大小", 90, false),
            ("文件数", 70, false), ("路径", 640, true),
        }));
    }

    private static TabPage MakePage(string title, ThemedGrid grid, (string Header, int Width, bool Fill)[] columns)
    {
        var page = new TabPage(title)
        {
            BackColor = Theme.Surface,
            Padding = new Padding(1),
        };

        grid.Dock = DockStyle.Fill;

        foreach (var (header, width, fillLast) in columns)
            grid.AddColumn(header, width, fillLast);

        page.Controls.Add(grid);
        return page;
    }

    private void BuildLog()
    {
        _logPanel.Dock = DockStyle.Bottom;
        _logPanel.Height = 168;
        _logPanel.BackColor = Theme.Surface;
        _logPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, 0, _logPanel.Width, 0);
        };

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = Theme.Surface,
        };
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 12, header.Height - 1, header.Width - 12, header.Height - 1);
        };

        _logTitle.Text = "执行日志";
        _logTitle.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
        _logTitle.ForeColor = Theme.TextMuted;
        _logTitle.AutoSize = true;
        _logTitle.Location = new Point(12, 6);
        _logTitle.BackColor = Color.Transparent;

        _logBox.Dock = DockStyle.Fill;
        _logBox.ReadOnly = true;
        _logBox.BorderStyle = BorderStyle.None;
        _logBox.BackColor = Color.FromArgb(252, 252, 253);
        _logBox.ForeColor = Color.FromArgb(51, 65, 85);
        _logBox.Font = new Font("Consolas", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
        _logBox.WordWrap = false;
        _logBox.ScrollBars = RichTextBoxScrollBars.Both;

        // RichTextBox 没有 Padding 属性（设了也被忽略），套一层同色容器补内边距，
        // 否则日志首列字符会紧贴左边框
        var logHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = _logBox.BackColor,
            Padding = new Padding(14, 2, 8, 8),
        };
        logHost.Controls.Add(_logBox);

        header.Controls.Add(_logTitle);
        _logPanel.Controls.Add(logHost);
        _logPanel.Controls.Add(header);
    }

    private void BuildFooter()
    {
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = 98;
        _footer.BackColor = Theme.Surface;
        _footer.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0);
        };

        // ── 选项行：FlowLayout 自动排布，不再用硬编码坐标（复选框文字曾被标签盖住）──
        var options = new FlowLayoutPanel
        {
            Location = new Point(10, 8),
            Size = new Size(760, 36),
            BackColor = Color.Transparent,
            WrapContents = false,
            AutoSize = false,
        };

        _chkDeep.Text = "深度扫描游戏目录";
        _chkDeep.AutoSize = true;
        _chkDeep.Margin = new Padding(8, 9, 24, 4);
        _chkDeep.ForeColor = Theme.TextMuted;
        _chkDeep.BackColor = Color.Transparent;

        _chkKernel.Text = "启用内核兜底 (BYOVD)";
        _chkKernel.AutoSize = true;
        _chkKernel.Margin = new Padding(0, 9, 24, 4);
        _chkKernel.ForeColor = Theme.TextMuted;
        _chkKernel.BackColor = Color.Transparent;

        _lblDriver.Text = "驱动路径";
        _lblDriver.AutoSize = true;
        _lblDriver.Margin = new Padding(0, 10, 6, 4);
        _lblDriver.ForeColor = Theme.TextMuted;
        _lblDriver.BackColor = Color.Transparent;

        _txtDriver.Margin = new Padding(0, 3, 0, 0);
        _txtDriver.Text = @"drivers\RTCore64.sys";

        options.Controls.AddRange(new Control[] { _chkDeep, _chkKernel, _lblDriver, _txtDriver });

        _actions.Location = new Point(14, 50);
        _actions.Size = new Size(760, 40);
        _actions.BackColor = Color.Transparent;
        _actions.WrapContents = false;
        _actions.AutoSize = false;

        SetupButton(_btnRescan, "重新扫描", 104);
        SetupButton(_btnKillOnly, "终止进程", 104);
        SetupButton(_btnFilesOnly, "删除文件", 96);
        SetupButton(_btnRestore, "还原服务", 96);
        SetupButton(_btnDiagnose, "内核诊断", 96);
        SetupButton(_btnOpenLog, "打开日志", 96);
        SetupButton(_btnDeep, "深度卸载", 104);
        _btnDeep.FillColor = Theme.Danger;   // 不可逆操作，红色描边与普通操作区分

        _actions.Controls.AddRange(new Control[]
        {
            _btnRescan, _btnKillOnly, _btnFilesOnly, _btnRestore,
            _btnDiagnose, _btnOpenLog, _btnDeep,
        });

        _btnClean.Text = "一键清理";
        _btnClean.Size = new Size(160, 42);
        _btnClean.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
        _btnClean.FillColor = Theme.Danger;
        _btnClean.HoverColor = Theme.DangerHot;
        _btnClean.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        _footer.Controls.AddRange(new Control[]
        {
            options, _actions, _btnClean,
        });

        _footer.Resize += (_, _) =>
        {
            _btnClean.Location = new Point(_footer.Width - _btnClean.Width - 20, 48);
            var room = _btnClean.Left - _actions.Left - 20;
            _actions.Width = Math.Max(200, room);
            options.Width = Math.Max(300, room);
        };

        _btnRescan.Click += async (_, _) => await ScanAsync();
        _btnClean.Click += async (_, _) => await CleanAllAsync();
        _btnKillOnly.Click += async (_, _) => await ExecuteAsync(OptKillOnly());
        _btnFilesOnly.Click += async (_, _) => await ExecuteAsync(OptFilesOnly());
        _btnDeep.Click += async (_, _) => await DeepUninstallAsync();
        _btnRestore.Click += OnRestore;
        _btnDiagnose.Click += OnDiagnose;
        _btnOpenLog.Click += OnOpenLog;
        _chkKernel.CheckedChanged += (_, _) => _txtDriver.Enabled = _chkKernel.Checked && !_busy;
        _txtDriver.Enabled = false;
    }

    private static void SetupButton(FlatActionButton b, string text, int width)
    {
        var slate = Color.FromArgb(71, 85, 105);
        b.Text = text;
        b.Size = new Size(width, 36);
        b.Margin = new Padding(0, 2, 8, 0);
        b.FillColor = slate;
        b.HoverColor = ControlPaint.Dark(slate, 0.08f);
        b.Outline = true;
    }

    private void BuildStatus()
    {
        _status.BackColor = Color.FromArgb(248, 250, 252);
        _status.SizingGrip = false;
        _status.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);

        _statusText.Text = "就绪";
        _statusText.ForeColor = Theme.TextMuted;
        // Spring 占满剩余空间，把右侧时间推到最右（仅靠 Alignment.Right 不会生效）
        _statusText.Spring = true;
        _statusText.TextAlign = ContentAlignment.MiddleLeft;

        _statusTime.Text = "";
        _statusTime.ForeColor = Theme.TextMuted;
        _statusTime.Alignment = ToolStripItemAlignment.Right;

        _status.Items.Add(_statusText);
        _status.Items.Add(_statusTime);
    }

    // ══════════════════════════ 日志 ══════════════════════════

    private void AppendLogThreadSafe(string line)
    {
        if (IsDisposed) return;

        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string>(AppendLogThreadSafe), line); }
            catch (InvalidOperationException) { /* 窗口已销毁 */ }
            return;
        }

        // 按日志级别着色，分级信息一眼可辨
        var color = LogColor(line);
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.SelectionLength = 0;
        _logBox.SelectionColor = color;
        _logBox.AppendText(line + Environment.NewLine);
        _logBox.SelectionColor = _logBox.ForeColor;

        // 裁剪超出的旧行：直接删掉前 1000 行的字符，保留 RTF 着色（重置 Lines 会洗掉颜色）
        if (_logBox.Lines.Length > 4000)
        {
            var cut = _logBox.GetFirstCharIndexFromLine(1000);
            if (cut > 0)
            {
                _logBox.Select(0, cut);
                _logBox.SelectedText = "";
            }
        }

        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }

    private static Color LogColor(string line)
    {
        if (line.Contains("[ERROR]")) return Theme.Danger;
        if (line.Contains("[WARN")) return Color.FromArgb(217, 119, 6);    // 琥珀色，比红色温和
        if (line.Contains("[OK")) return Theme.Success;
        return Color.FromArgb(51, 65, 85);                                  // 深石板灰
    }

    // ══════════════════════════ 动作 ══════════════════════════

    /// <summary>
    /// 「终止进程」= 停止服务/卸载驱动 + 终止进程，但**不修改服务启动类型、不删除文件**。
    /// 这样杀完不会被服务守护拉起，同时下次启动游戏 ACE 仍能按 Demand 正常拉起。
    /// </summary>
    private CleanupOptions OptKillOnly()
    {
        Log.Info("模式：终止进程（停止服务 + 卸载驱动 + 终止进程；不改启动类型、不删文件）");
        return new CleanupOptions
        {
            DisableServices = false,   // 保留 Demand，下次开游戏能正常拉起
            StopServices = true,       // 关键：不停服务的话守护会在数百毫秒内重启进程
            DeleteFiles = false,
            UseKernelFallback = _chkKernel.Checked,
            ByovdDriverPath = ResolveDriverPath(),
        };
    }

    /// <summary>「删除文件」= 只清理文件落点，不动服务、不杀进程。</summary>
    private CleanupOptions OptFilesOnly()
    {
        Log.Info("模式：删除文件（只清理文件落点；不动服务、不终止进程）");
        return new CleanupOptions
        {
            DisableServices = false,
            StopServices = false,
            KillProcesses = false,
            DeleteFiles = true,
        };
    }

    private async Task ScanAsync()
    {
        if (_busy) return;
        SetBusy(true, "正在扫描...");

        try
        {
            var deep = _chkDeep.Checked;
            var report = await Task.Run(() => _engine.Scan(deep));
            _lastReport = report;
            RenderReport(report);
            SetStatus(report.AnythingFound
                ? $"扫描完成：{report.TotalProcesses} 个进程 / {report.TotalServices} 个服务 / {report.Targets.Count} 个落点"
                : "扫描完成：本机未发现 ACE 相关对象");
        }
        catch (Exception ex)
        {
            Log.Error($"扫描异常: {ex.Message}");
            SetStatus("扫描失败，详见日志");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task CleanAllAsync()
    {
        if (_busy) return;

        if (_lastReport is null || !_lastReport.AnythingFound)
        {
            MessageBox.Show(this, "当前没有可清理的目标，请先点击「重新扫描」。",
                "无可清理对象", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var mb = MessageBox.Show(this,
            "即将执行以下操作：\n\n" +
            $"   · 禁用并停止   {_lastReport.Services.Count} 个 ACE 服务 / 内核驱动\n" +
            $"   · 终止         {_lastReport.Processes.Count} 个 ACE 进程\n" +
            $"   · 删除         {_lastReport.Targets.Count} 个落点（{_lastReport.TotalBytes / 1024.0 / 1024:F1} MB）\n\n" +
            "被占用的文件会登记为「重启后删除」。\n" +
            "此操作不可撤销，是否继续？",
            "确认清理", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);

        if (mb != DialogResult.OK) return;

        await ExecuteAsync(new CleanupOptions
        {
            UseKernelFallback = _chkKernel.Checked,
            ByovdDriverPath = ResolveDriverPath(),
        });
    }

    /// <summary>深度卸载：一键清理 + 抹除服务注册项 / 注册表 / 快捷方式，不可逆。</summary>
    private async Task DeepUninstallAsync()
    {
        if (_busy) return;

        if (_lastReport is null || !_lastReport.AnythingFound)
        {
            MessageBox.Show(this, "当前没有可卸载的目标，请先点击「重新扫描」。",
                "无可卸载对象", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var mb = MessageBox.Show(this,
            "深度卸载 = 一键清理 + 抹除系统注册痕迹。\n\n" +
            "在普通清理之上，还会额外执行以下【不可逆】操作：\n\n" +
            $"   · 删除 {_lastReport.Services.Count} 个服务注册项（DeleteService，非仅禁用）\n" +
            "   · 删除「应用和功能」里的 AntiCheatExpert 卸载条目\n" +
            "   · 删除 HKLM / HKCU 下的 AntiCheatExpert 注册表主键\n" +
            "   · 删除开始菜单与桌面快捷方式\n" +
            "   · 不再保留 Uninstaller.exe（会一并删除）\n\n" +
            "完成后「还原服务」无法恢复，官方卸载器也已被移除。\n" +
            "如果只是想临时关掉 ACE，请用「终止进程」。\n\n" +
            "确认执行深度卸载？",
            "深度卸载（不可逆）", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (mb != DialogResult.OK) return;

        await ExecuteAsync(new CleanupOptions
        {
            DeepUninstall = true,
            PreserveUninstaller = false,
            UseKernelFallback = _chkKernel.Checked,
            ByovdDriverPath = ResolveDriverPath(),
        });
    }

    private async Task ExecuteAsync(CleanupOptions opt)
    {
        if (_busy) return;
        SetBusy(true, "正在执行清理...");

        try
        {
            var report = _lastReport ?? await Task.Run(() => _engine.Scan(false));
            var result = await Task.Run(() => _engine.Run(report, opt));

            Log.Info("── 汇总 ────────────────────────────────");
            Log.Info($"进程: {result.KillReports.Count(r => r.Success)}/{result.KillReports.Count} 已终止");
            Log.Info($"文件: {result.FilesDeleted} 已删 / {result.FilesFailed} 失败");

            if (result.ServiceEntriesDeleted > 0 || result.RegistryKeysDeleted > 0
                || result.ShortcutsDeleted > 0)
            {
                Log.Info($"深度卸载: 服务注册项 {result.ServiceEntriesDeleted} / " +
                         $"注册表项 {result.RegistryKeysDeleted} / 快捷方式 {result.ShortcutsDeleted}");
                if (result.DeepFailures.Count > 0)
                    Log.Warn($"深度卸载有 {result.DeepFailures.Count} 项未清除（见上方日志）");
            }

            if (!string.IsNullOrEmpty(result.KernelDetail))
                Log.Info($"内核兜底: {result.KernelDetail}");
            if (result.RebootRequired)
                Log.Warn("部分文件已登记重启后删除，请重启系统完成清理");

            SetStatus(result.Success ? "清理完成" : "清理完成，仍有残留（见日志）");

            var fresh = await Task.Run(() => _engine.Scan(false));
            _lastReport = fresh;
            RenderReport(fresh);
        }
        catch (Exception ex)
        {
            Log.Error($"执行异常: {ex}");
            SetStatus("执行失败，详见日志");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnRestore(object? sender, EventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "正在还原服务启动类型...");

        try
        {
            // 全量注册表扫描 + ChangeServiceConfig 是慢操作，放后台线程避免 UI 卡死
            var count = await Task.Run(() =>
            {
                var services = ServiceHelper.Scan();
                foreach (var svc in services)
                    ServiceHelper.RestoreAutoStart(svc);
                return services.Count;
            });

            MessageBox.Show(this,
                $"已将 {count} 个 ACE 服务还原为「手动启动」。\n\n" +
                "注意：若 ACE 文件已被删除，需要重新启动游戏才会重新部署。",
                "还原完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log.Error($"还原服务失败: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnDiagnose(object? sender, EventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "正在收集诊断信息...");

        // 后台线程不能读 WinForms 控件，先在 UI 线程取值
        var kernelEnabled = _chkKernel.Checked;
        var driverPath = ResolveDriverPath();

        try
        {
            // bcdedit / 进程枚举 / 服务枚举都是阻塞调用，放后台线程
            var text = await Task.Run(() =>
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"操作系统      : {Environment.OSVersion.Version}  (Build {Environment.OSVersion.Version.Build})");
                sb.AppendLine($"管理员权限    : {(ElevationHelper.IsAdministrator() ? "是" : "否")}");
                sb.AppendLine($"测试签名模式  : {(ElevationHelper.TestSigningEnabled() ? "已启用" : "未启用")}");
                sb.AppendLine($"已启用特权    : {string.Join(", ", PrivilegeHelper.EnabledPrivileges)}");
                sb.AppendLine();

                sb.AppendLine("EPROCESS 偏移（运行时解析）:");

                if (kernelEnabled && !string.IsNullOrEmpty(driverPath) && File.Exists(driverPath))
                {
                    if (ByovdLoader.Load(driverPath, "AceCleanerDiagByovd", out var loadDetail))
                    {
                        try
                        {
                            using var mem = new RtcCore64Memory();
                            var samples = ProcessScanner.ScanProtectionSamples();
                            sb.AppendLine($"  样本: 正 {samples.Count(s => s.Protection > 0)} / " +
                                          $"负 {samples.Count(s => s.Protection == 0)}");

                            var offs = RuntimeEprocessResolver.Resolve(mem, samples, out var resolveDiag);
                            sb.AppendLine($"  {resolveDiag}");
                            if (offs is not null)
                            {
                                sb.AppendLine($"  UniqueProcessId    = 0x{offs.UniqueProcessId:X}");
                                sb.AppendLine($"  ActiveProcessLinks = 0x{offs.ActiveProcessLinks:X}");
                                sb.AppendLine($"  Protection         = {(offs.Protection >= 0 ? $"0x{offs.Protection:X}" : "未解析")}");
                                sb.AppendLine($"  ImageFileName      = {(offs.ImageFileName >= 0 ? $"0x{offs.ImageFileName:X}" : "未解析")}");
                            }
                        }
                        finally
                        {
                            ByovdLoader.Unload("AceCleanerDiagByovd", out _);
                        }
                    }
                    else
                    {
                        sb.AppendLine($"  BYOVD 驱动加载失败: {loadDetail}");
                    }
                }
                else
                {
                    sb.AppendLine("  未解析（勾选「启用内核兜底」并提供有效驱动后可现场解析）");
                }
                sb.AppendLine();

                var procs = ProcessScanner.Scan();
                sb.AppendLine($"ACE 进程 {procs.Count} 个:");
                foreach (var p in procs)
                    sb.AppendLine($"  {p.Name,-32} PID={p.Pid,-7} {p.ProtectionText}");

                var svcs = ServiceHelper.Scan();
                sb.AppendLine();
                sb.AppendLine($"ACE 服务 / 驱动 {svcs.Count} 个:");
                foreach (var s in svcs)
                    sb.AppendLine($"  {s.Name,-26} {s.KindText,-8} {s.StartText,-8} {s.ImagePath}");
                return sb.ToString();
            });

            Log.Info("诊断信息已生成");
            MessageBox.Show(this, text, "内核诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log.Error($"生成诊断信息失败: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnOpenLog(object? sender, EventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Log.LogDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Log.LogDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Log.Error($"打开日志目录失败: {ex.Message}");
        }
    }

    private string? ResolveDriverPath()
    {
        var raw = _txtDriver.Text.Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        return Path.IsPathRooted(raw) ? raw : Path.Combine(AppContext.BaseDirectory, raw);
    }

    // ══════════════════════════ 渲染 ══════════════════════════

    private void RenderReport(ScanReport report)
    {
        _gridProcess.Fill(report.Processes.Select(p => (
            new[]
            {
                p.Pid.ToString(), p.ParentPid.ToString(), p.Name, p.ProtectionText, p.Path,
            },
            p.Protected ? Theme.Danger : (Color?)null)));

        _gridService.Fill(report.Services.Select(s => (
            new[]
            {
                s.Name, s.KindText, s.StartText, s.DisplayName, s.ImagePath,
            },
            s.IsDriver ? (Color?)Color.FromArgb(30, 64, 175) : null)));

        _gridFiles.Fill(report.Targets.Select(t => (
            new[]
            {
                t.Source, t.IsDirectory ? "目录" : "文件", t.SizeText,
                t.FileCount.ToString(), t.Path,
            },
            (Color?)null)));

        _cardService.Value = report.TotalServices.ToString();
        _cardProcess.Value = report.TotalProcesses.ToString();
        _cardFile.Value = report.Targets.Count.ToString();
        _cardSize.Value = FormatSize(report.TotalBytes);

        _statusTime.Text = $"扫描于 {report.ScannedAt:HH:mm:ss}";
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:F1} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:F2} GB",
    };

    private void SetStatus(string text) => _statusText.Text = text;

    private void SetBusy(bool busy, string? status = null)
    {
        _busy = busy;

        foreach (var b in new[]
                 {
                     _btnRescan, _btnClean, _btnKillOnly, _btnFilesOnly,
                     _btnRestore, _btnDiagnose, _btnOpenLog, _btnDeep,
                 })
        {
            b.Enabled = !busy;
        }

        _chkDeep.Enabled = !busy;
        _chkKernel.Enabled = !busy;
        _txtDriver.Enabled = !busy && _chkKernel.Checked;

        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        _statusText.Text = status ?? (busy ? "处理中..." : "就绪");
    }
}
