using AceCleaner.Core;

namespace AceCleaner;

internal static class Program
{
    private const string MutexName = @"Global\AceCleaner.SingleInstance.v1";

    [STAThread]
    private static int Main(string[] args)
    {
        Log.Init();

        // 命令行模式（--scan / --dry / --deep / --kernel / --scan-only）
        if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal))
            return CliRunner.Run(args);

        // 单实例：已有一个 GUI 在跑就直接提示
        using var mutex = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("AceCleaner 已经在运行中。", "AceCleaner",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        ApplicationConfiguration.Initialize();

        if (!ElevationHelper.IsAdministrator())
        {
            Log.Write("WARN", "当前进程无管理员权限，尝试以管理员身份重启。");
            ElevationHelper.RelaunchAsAdmin();
            return 0;
        }

        Application.ThreadException += (_, e) => Log.Error($"未捕获异常: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error($"致命异常: {e.ExceptionObject}");

        Log.Write("INFO", $"AceCleaner 启动 | OS {Environment.OSVersion.Version} Build {Environment.OSVersion.Version.Build}");
        Application.Run(new MainForm());
        return 0;
    }
}
