using AceCleaner.Core;

namespace AceCleaner.Cli;

/// <summary>
/// 无 GUI、无提权清单的验证入口。用于在 CI / 沙箱中验证扫描与清理引擎，
/// 与 GUI 完全共享同一份 Core 源码（Compile Include 链接）。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Log.Init();
        Log.OnLog += line => Console.WriteLine(line);

        var deep   = Has(args, "--deep");
        var dry    = Has(args, "--dry");
        var kernel = Has(args, "--kernel");
        var onlyScan = Has(args, "--scan-only");
        var uninstall = Has(args, "--uninstall");

        Console.WriteLine("════════ AceCleaner CLI ════════");
        Console.WriteLine($"  管理员      : {ElevationHelper.IsAdministrator()}");
        Console.WriteLine($"  OS Build    : {Environment.OSVersion.Version.Build}");
        Console.WriteLine($"  TestSigning : {ElevationHelper.TestSigningEnabled()}");
        Console.WriteLine($"  deep={deep} dry={dry} kernel={kernel}");
        Console.WriteLine();

        PrivilegeHelper.EnableAll();

        var engine = new CleanupEngine();
        var report = engine.Scan(deep);

        Console.WriteLine();
        Console.WriteLine("════════ 扫描结果 ════════");
        Console.WriteLine($"  进程 {report.Processes.Count} | 服务/驱动 {report.Services.Count} | 文件落点 {report.Targets.Count}");
        Console.WriteLine();

        foreach (var p in report.Processes)
            Console.WriteLine($"  [PROC] PID={p.Pid,-7} {p.Name,-32} {p.ProtectionText,-18} {p.Path}");
        foreach (var s in report.Services)
            Console.WriteLine($"  [SVC ] {s.Name,-26} {s.KindText,-8} {s.StartText,-8} {s.ImagePath}");
        foreach (var t in report.Targets)
            Console.WriteLine($"  [FILE] {t.Source,-8} {t.SizeText,10} {t.FileCount,5} 个  {t.Path}");

        if (onlyScan)
        {
            Console.WriteLine();
            Console.WriteLine("(--scan-only，未执行任何清理动作)");
            return 0;
        }

        if (!report.AnythingFound)
        {
            Console.WriteLine("  未发现 ACE 相关对象，无需清理。");
            return 0;
        }

        Console.WriteLine();
        var opt = new CleanupOptions
        {
            DryRun = dry,
            DeepUninstall = uninstall,
            PreserveUninstaller = !uninstall,
            UseKernelFallback = kernel,
            ByovdDriverPath = Path.Combine(AppContext.BaseDirectory, "drivers", "RTCore64.sys"),
        };

        var result = engine.Run(report, opt);

        Console.WriteLine();
        Console.WriteLine("════════ 执行结果 ════════");
        Console.WriteLine($"  进程终止 : {result.KillReports.Count(r => r.Success)} / {result.KillReports.Count}");
        Console.WriteLine($"  文件删除 : {result.FilesDeleted} 成功 / {result.FilesFailed} 失败");
        Console.WriteLine($"  服务失败 : {result.ServiceFailures.Count}");
        Console.WriteLine($"  需重启   : {result.RebootRequired}");
        if (!string.IsNullOrEmpty(result.KernelDetail))
            Console.WriteLine($"  内核兜底 : {result.KernelDetail}");
        Console.WriteLine($"  总体结论 : {(result.Success ? "清理完成" : "存在残留")}");

        return result.Success ? 0 : 2;
    }

    private static bool Has(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
}
