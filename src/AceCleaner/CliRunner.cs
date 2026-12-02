using System.Runtime.InteropServices;
using AceCleaner.Core;

namespace AceCleaner;

/// <summary>
/// 命令行模式：AceCleaner.exe --scan [--deep] [--dry]
/// 用于验证扫描/清理逻辑而不弹 GUI，也方便批量部署。
/// </summary>
internal static class CliRunner
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    public static int Run(string[] args)
    {
        if (!AttachConsole(-1)) AllocConsole();

        var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        Console.SetOut(stdout);
        Console.SetError(stdout);

        var deep = args.Contains("--deep", StringComparer.OrdinalIgnoreCase);
        var dry = args.Contains("--dry", StringComparer.OrdinalIgnoreCase);
        var kernel = args.Contains("--kernel", StringComparer.OrdinalIgnoreCase);

        Log.OnLog += line => Console.WriteLine(line);

        Console.WriteLine("AceCleaner CLI");
        Console.WriteLine($"  管理员: {ElevationHelper.IsAdministrator()}");
        Console.WriteLine($"  深度扫描: {deep}   演练模式: {dry}   内核兜底: {kernel}");
        Console.WriteLine();

        var engine = new CleanupEngine();
        var report = engine.Scan(deep);

        Console.WriteLine();
        Console.WriteLine("═══ 扫描结果 ═══");
        foreach (var p in report.Processes)
            Console.WriteLine($"  [进程] {p.Name,-32} PID={p.Pid,-7} {p.ProtectionText}");
        foreach (var s in report.Services)
            Console.WriteLine($"  [服务] {s.Name,-24} {s.KindText,-8} {s.StartText,-7} {s.ImagePath}");
        foreach (var t in report.Targets)
            Console.WriteLine($"  [文件] {t.Source,-8} {t.SizeText,10}  {t.Path}");

        if (!report.AnythingFound)
        {
            Console.WriteLine("  未发现 ACE 相关对象。");
            return 0;
        }

        var opt = new CleanupOptions
        {
            DryRun = dry,
            UseKernelFallback = kernel,
            ByovdDriverPath = Path.Combine(AppContext.BaseDirectory, "drivers", "RTCore64.sys"),
        };

        var result = engine.Run(report, opt);

        Console.WriteLine();
        Console.WriteLine("═══ 执行结果 ═══");
        Console.WriteLine($"  进程: {result.KillReports.Count(r => r.Success)}/{result.KillReports.Count} 已终止");
        Console.WriteLine($"  文件: {result.FilesDeleted} 已删 / {result.FilesFailed} 失败");
        Console.WriteLine($"  需重启: {result.RebootRequired}");
        if (!string.IsNullOrEmpty(result.KernelDetail))
            Console.WriteLine($"  内核: {result.KernelDetail}");

        return result.Success ? 0 : 2;
    }
}
