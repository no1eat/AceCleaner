using System.Diagnostics;
using System.Security.Principal;

namespace AceCleaner.Core;

public static class ElevationHelper
{
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>以 runas 重新拉起自身（UAC 提权）。</summary>
    public static bool RelaunchAsAdmin()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory,
        };

        try
        {
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("ERROR", $"提权重启失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>判断当前是否已启用测试签名模式（加载自签驱动需要）。</summary>
    public static bool TestSigningEnabled()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "bcdedit.exe",
                Arguments = "/enum {current}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return false;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return output.Contains("testsigning", StringComparison.OrdinalIgnoreCase)
                   && !output.Contains("testsigning             No", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
