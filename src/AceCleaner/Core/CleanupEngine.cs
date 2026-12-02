namespace AceCleaner.Core;

public sealed class ScanReport
{
    public List<AceProcess> Processes { get; } = new();
    public List<AceService> Services { get; } = new();
    public List<CleanTarget> Targets { get; } = new();
    public DateTime ScannedAt { get; } = DateTime.Now;

    public int TotalProcesses => Processes.Count;
    public int TotalServices => Services.Count;
    public long TotalBytes => Targets.Sum(t => t.TotalBytes);
    public bool AnythingFound => Processes.Count + Services.Count + Targets.Count > 0;
}

public sealed class CleanupOptions
{
    public bool DisableServices { get; set; } = true;
    public bool StopServices { get; set; } = true;
    public bool KillProcesses { get; set; } = true;
    public bool DeleteFiles { get; set; } = true;
    public bool UseKernelFallback { get; set; }
    public bool DryRun { get; set; }

    /// <summary>深度卸载：删除服务注册项、清注册表卸载信息、删快捷方式。不可逆。</summary>
    public bool DeepUninstall { get; set; }

    /// <summary>是否保留官方 Uninstaller.exe。普通清理保留，深度卸载时置 false。</summary>
    public bool PreserveUninstaller { get; set; } = true;

    public string? ByovdDriverPath { get; set; } = @"drivers\RTCore64.sys";
    public string ByovdServiceName { get; set; } = "AceCleanerByovd";
}

public sealed class CleanupResult
{
    public List<KillReport> KillReports { get; } = new();
    public List<string> ServiceFailures { get; } = new();
    public int FilesDeleted { get; set; }
    public int FilesFailed { get; set; }
    public bool RebootRequired { get; set; }
    public string KernelDetail { get; set; } = "";
    public bool Success { get; set; }

    // 深度卸载统计
    public int ServiceEntriesDeleted { get; set; }
    public int RegistryKeysDeleted { get; set; }
    public int ShortcutsDeleted { get; set; }
    public List<string> DeepFailures { get; } = new();
}

public sealed class CleanupEngine
{
    private readonly Action<string> _log;

    public CleanupEngine(Action<string>? log = null)
    {
        _log = log ?? (s => Log.Info(s));
    }

    public ScanReport Scan(bool deepGameScan)
    {
        var report = new ScanReport();

        PrivilegeHelper.EnableAll();

        Log.Info("── 阶段 0：扫描 ─────────────────────────");
        report.Processes.AddRange(ProcessScanner.Scan());
        Log.Info($"发现 ACE 进程 {report.Processes.Count} 个");

        report.Services.AddRange(ServiceHelper.Scan());
        Log.Info($"发现 ACE 服务/驱动 {report.Services.Count} 个");

        // 把已扫到的服务 / 进程一起传进去：它们携带绝对映像路径，
        // 能反推出非系统盘的 ACE 安装目录，比全盘扫描更精准
        report.Targets.AddRange(FileCleaner.Scan(deepGameScan, report.Services, report.Processes, _log));
        Log.Info($"发现 ACE 文件落点 {report.Targets.Count} 个，合计 {report.Targets.Sum(t => t.TotalBytes) / 1024.0 / 1024:F2} MB");

        return report;
    }

    public CleanupResult Run(ScanReport report, CleanupOptions opt)
    {
        var result = new CleanupResult();
        PrivilegeHelper.EnableAll();

        // ── 阶段 1：禁用服务（必须先做，否则杀完立刻被拉起）──
        if (opt.DisableServices)
        {
            Log.Info("── 阶段 1：禁用服务/驱动 ─────────────────");
            foreach (var svc in report.Services)
            {
                if (opt.DryRun) { Log.Info($"[演练] 禁用 {svc.Name}"); continue; }
                if (!ServiceHelper.Disable(svc)) result.ServiceFailures.Add($"disable:{svc.Name}");
            }
        }

        // ── 阶段 2：停止服务 / 卸载驱动 ──
        if (opt.StopServices)
        {
            Log.Info("── 阶段 2：停止服务/卸载驱动 ──────────────");
            foreach (var svc in report.Services)
            {
                if (opt.DryRun) { Log.Info($"[演练] 停止 {svc.Name}"); continue; }
                if (!ServiceHelper.Stop(svc)) result.ServiceFailures.Add($"stop:{svc.Name}");
            }
        }

        // ── 阶段 3：终止进程 ──
        if (opt.KillProcesses)
        {
            Log.Info("── 阶段 3：终止进程 ──────────────────────");
            var live = ProcessScanner.Scan();

            if (opt.DryRun)
            {
                foreach (var p in live) Log.Info($"[演练] 终止 {p.Name} (PID {p.Pid}) {p.ProtectionText}");
            }
            else
            {
                var reports = ProcessKiller.KillLoop(live, rounds: 4, delayMs: 350);
                result.KillReports.AddRange(reports);

                // 仍有 PPL 存活 → 内核路径
                var protectedLeft = reports
                    .Where(r => r.Outcome == KillOutcome.ProtectedNeedsKernel)
                    .ToList();

                if (protectedLeft.Count > 0 && opt.UseKernelFallback)
                {
                    result.KernelDetail = RunKernelFallback(protectedLeft, opt);
                }
                else if (protectedLeft.Count > 0)
                {
                    Log.Warn($"有 {protectedLeft.Count} 个进程受 PPL 保护未终止（未启用内核兜底）");
                }
            }
        }

        // ── 阶段 4：删除文件 ──
        if (opt.DeleteFiles)
        {
            Log.Info("── 阶段 4：删除残留文件 ──────────────────");
            foreach (var t in report.Targets)
            {
                FileCleaner.Delete(t, opt.DryRun, opt.PreserveUninstaller);
                // 成败与计数解耦：DeleteDirectoryTree 的返回值只反映根目录删除结果，
                // 单文件失败必须无条件累加，否则会产出"X 已删 / 0 失败"的假报告
                result.FilesDeleted += t.DeletedFiles;
                result.FilesFailed += t.FailedFiles;
                if (t.PendingReboot) result.RebootRequired = true;
            }
        }

        // ── 阶段 4b：深度卸载（仅 DeepUninstall 模式）──
        if (opt.DeepUninstall)
        {
            Log.Info("── 阶段 4b：深度卸载（不可逆）─────────────");

            result.ServiceEntriesDeleted = DeepUninstaller.DeleteServiceEntries(
                report.Services, opt.DryRun, result.DeepFailures);

            result.RegistryKeysDeleted = DeepUninstaller.CleanRegistry(
                opt.DryRun, result.DeepFailures);

            result.ShortcutsDeleted = DeepUninstaller.RemoveShortcuts(
                opt.DryRun, result.DeepFailures);

            Log.Info($"深度卸载统计：服务注册项 {result.ServiceEntriesDeleted} / " +
                     $"注册表项 {result.RegistryKeysDeleted} / 快捷方式 {result.ShortcutsDeleted}");

            if (result.DeepFailures.Count > 0)
            {
                Log.Warn($"{result.DeepFailures.Count} 项未能清除，重启后可重试：");
                foreach (var f in result.DeepFailures.Take(10)) Log.Warn($"  {f}");
            }
        }

        // ── 阶段 5：复核 ──
        Log.Info("── 阶段 5：复核 ──────────────────────────");
        var remainProc = ProcessScanner.Scan();
        var remainSvc = ServiceHelper.Scan();
        var remainFiles = FileCleaner.Scan(false, remainSvc, remainProc);

        Log.Info($"复核结果：进程 {remainProc.Count} / 服务 {remainSvc.Count} / 文件落点 {remainFiles.Count}");

        // 「只剩官方卸载器」的目录不算残留，单独列出
        var preservedOnly = remainFiles.Where(f => f.IsDirectory && AceCatalog.IsOnlyPreserved(f.Path)).ToList();
        var realResidue = remainFiles.Except(preservedOnly).ToList();

        foreach (var p in remainProc)
            Log.Warn($"  残留进程: {p.Name} (PID {p.Pid}) {p.ProtectionText}");
        foreach (var s in remainSvc)
            Log.Warn($"  残留服务: {s.Name} [{s.KindText}] {s.StartText}");
        foreach (var f in realResidue)
            Log.Warn($"  残留文件: {f.Path}");
        foreach (var f in preservedOnly)
            Log.Info($"  已保留官方卸载器: {f.Path}\\Uninstaller.exe");

        result.Success = remainProc.Count == 0 && remainSvc.Count == 0;
        return result;
    }

    /// <summary>PPL 兜底：加载 BYOVD → 清 PS_PROTECTION → 用户态 TerminateProcess → 卸载。</summary>
    private string RunKernelFallback(List<KillReport> protectedProcs, CleanupOptions opt)
    {
        Log.Info("── 阶段 3b：内核兜底（BYOVD）─────────────");

        if (opt.DryRun) return "演练模式，跳过";

        var driverPath = opt.ByovdDriverPath;
        if (string.IsNullOrEmpty(driverPath) || !File.Exists(driverPath))
        {
            var msg = $"未找到 BYOVD 驱动: {driverPath}，跳过内核兜底";
            Log.Warn(msg);
            return msg;
        }

        if (!ByovdLoader.Load(driverPath, opt.ByovdServiceName, out var loadDetail))
        {
            Log.Error(loadDetail);
            return loadDetail;
        }

        var sb = new System.Text.StringBuilder();

        try
        {
            using var mem = new RtcCore64Memory();
            if (!mem.IsAvailable)
            {
                sb.AppendLine("RTCore64 设备不可用");
                return sb.ToString();
            }

            // 正负样本取自**全系统**进程，而不是只看 ACE 进程 ——
            // lsass / csrss / services 这些常驻 PPL 进程才是稳定锚点
            var samples = ProcessScanner.ScanProtectionSamples();
            Log.Info($"Protection 样本: 正 {samples.Count(s => s.Protection > 0)} 个 / " +
                     $"负 {samples.Count(s => s.Protection == 0)} 个");

            // 运行时从内存特征定位 EPROCESS 字段，不再依赖硬编码偏移表
            var offsets = RuntimeEprocessResolver.Resolve(mem, samples, out var resolveDiag);
            Log.Info(resolveDiag);

            if (offsets is null || offsets.Protection < 0)
            {
                var msg = "EPROCESS 字段运行时解析失败，内核兜底中止（拒绝按猜测写内核）";
                Log.Error(msg);
                sb.AppendLine(msg);
                return sb.ToString();
            }

            Log.Info($"使用 EPROCESS 偏移(运行时解析): pid=0x{offsets.UniqueProcessId:X} " +
                     $"links=0x{offsets.ActiveProcessLinks:X} prot=0x{offsets.Protection:X}");

            foreach (var rep in protectedProcs)
            {
                try
                {
                    if (KernelProcessTools.ClearProtection(mem, (uint)rep.Pid, offsets, out var detail))
                    {
                        Log.Ok($"[{rep.Name}] {detail}");
                        sb.AppendLine($"{rep.Name}: {detail}");

                        // 保护位已清，回到用户态正常终止
                        var proc = new AceProcess { Pid = rep.Pid, Name = rep.Name };
                        var r = ProcessKiller.Kill(proc);
                        rep.Outcome = r.Outcome;
                        rep.Detail = $"{detail} → {r.Detail}";
                    }
                    else
                    {
                        Log.Warn($"[{rep.Name}] {detail}");
                        sb.AppendLine($"{rep.Name}: 失败 {detail}");
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"[{rep.Name}] 内核路径异常: {ex.Message}");
                    sb.AppendLine($"{rep.Name}: 异常 {ex.Message}");
                }
            }
        }
        finally
        {
            ByovdLoader.Unload(opt.ByovdServiceName, out _);
            Log.Info("BYOVD 驱动已卸载");
        }

        return sb.ToString();
    }
}
