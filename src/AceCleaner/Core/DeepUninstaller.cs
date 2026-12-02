using Microsoft.Win32;

namespace AceCleaner.Core;

/// <summary>
/// 深度卸载：在普通清理之上，额外抹掉系统层面的注册痕迹。
/// 与「一键清理」的差别是——这里做的事**不可逆**：
///   · DeleteService 而不是把 Start 改成 Disabled
///   · 删除「应用和功能」卸载项
///   · 删除厂商注册表主键
///   · 删除开始菜单 / 桌面快捷方式
/// </summary>
public static class DeepUninstaller
{
    private const string UninstallX64 = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallX86 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly string[] VendorKeys =
    {
        @"SOFTWARE\AntiCheatExpert",
        @"SOFTWARE\WOW6432Node\AntiCheatExpert",
        @"SOFTWARE\SGuard",
        @"SOFTWARE\ACEGuard",
    };

    // ══════════════════ 服务注册项 ══════════════════

    public static int DeleteServiceEntries(IEnumerable<AceService> services, bool dryRun, List<string> failures)
    {
        var count = 0;

        foreach (var svc in services)
        {
            if (dryRun)
            {
                Log.Info($"[演练] 删除服务注册项: {svc.Name}");
                count++;
                continue;
            }

            if (ServiceHelper.Delete(svc))
            {
                count++;
            }
            else
            {
                failures.Add($"service:{svc.Name}");
            }
        }

        return count;
    }

    // ══════════════════ 注册表 ══════════════════

    public static int CleanRegistry(bool dryRun, List<string> failures)
    {
        var count = 0;

        count += CleanUninstallBranch(Registry.LocalMachine, UninstallX64, "HKLM", dryRun, failures);
        count += CleanUninstallBranch(Registry.LocalMachine, UninstallX86, "HKLM", dryRun, failures);
        count += CleanUninstallBranch(Registry.CurrentUser, UninstallX64, "HKCU", dryRun, failures);

        foreach (var sub in VendorKeys)
        {
            count += DeleteVendorKey(Registry.LocalMachine, sub, "HKLM", dryRun, failures);
            count += DeleteVendorKey(Registry.CurrentUser, sub, "HKCU", dryRun, failures);
        }

        return count;
    }

    private static int CleanUninstallBranch(
        RegistryKey hive, string rootPath, string hiveName, bool dryRun, List<string> failures)
    {
        var count = 0;

        try
        {
            using var root = hive.OpenSubKey(rootPath);
            if (root is null) return 0;

            foreach (var name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name);
                if (key is null) continue;

                var display = key.GetValue("DisplayName") as string ?? "";
                var uninstall = key.GetValue("UninstallString") as string ?? "";
                var installLoc = key.GetValue("InstallLocation") as string ?? "";

                // 排除其他反作弊（EasyAntiCheat 的 DisplayName 也含 "AntiCheat"）
                if (AceCatalog.IsExcluded(display) || AceCatalog.IsExcluded(uninstall)) continue;

                var hit = display.Contains("AntiCheatExpert", StringComparison.OrdinalIgnoreCase)
                          || uninstall.Contains("AntiCheatExpert", StringComparison.OrdinalIgnoreCase)
                          || installLoc.Contains("AntiCheatExpert", StringComparison.OrdinalIgnoreCase);

                if (!hit) continue;

                if (dryRun)
                {
                    Log.Info($"[演练] 删除卸载项: {hiveName}\\{rootPath}\\{name}  ({display})");
                    count++;
                    continue;
                }

                try
                {
                    root.DeleteSubKeyTree(name, false);
                    Log.Ok($"已删除卸载项: {display} ({name})");
                    count++;
                }
                catch (Exception ex)
                {
                    Log.Warn($"删除卸载项失败 {name}: {ex.Message}");
                    failures.Add($"uninstall:{name}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"枚举 {hiveName}\\{rootPath} 失败: {ex.Message}");
        }

        return count;
    }

    private static int DeleteVendorKey(
        RegistryKey hive, string subPath, string hiveName, bool dryRun, List<string> failures)
    {
        try
        {
            using var probe = hive.OpenSubKey(subPath);
            if (probe is null) return 0;

            if (dryRun)
            {
                Log.Info($"[演练] 删除注册表键: {hiveName}\\{subPath}");
                return 1;
            }

            hive.DeleteSubKeyTree(subPath, false);
            Log.Ok($"已删除注册表键: {hiveName}\\{subPath}");
            return 1;
        }
        catch (Exception ex)
        {
            Log.Warn($"删除 {hiveName}\\{subPath} 失败: {ex.Message}");
            failures.Add($"regkey:{hiveName}\\{subPath}");
            return 0;
        }
    }

    // ══════════════════ 快捷方式 ══════════════════

    public static int RemoveShortcuts(bool dryRun, List<string> failures)
    {
        var targets = new List<string>();

        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                     Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                 })
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;

            var dir = Path.Combine(folder, "AntiCheatExpert");
            if (Directory.Exists(dir)) targets.Add(dir);

            foreach (var lnk in Directory.EnumerateFiles(folder, "*AntiCheat*.lnk"))
                targets.Add(lnk);
        }

        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                     Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                 })
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;

            foreach (var lnk in Directory.EnumerateFiles(folder, "*AntiCheat*.lnk"))
                targets.Add(lnk);
        }

        var count = 0;

        foreach (var t in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (dryRun)
            {
                Log.Info($"[演练] 删除快捷方式: {t}");
                count++;
                continue;
            }

            try
            {
                if (Directory.Exists(t))
                {
                    // 逐层删，不用 Directory.Delete(recursive) 保险一些
                    foreach (var f in Directory.EnumerateFiles(t, "*", SearchOption.AllDirectories))
                        File.Delete(f);

                    foreach (var d in Directory
                                 .EnumerateDirectories(t, "*", SearchOption.AllDirectories)
                                 .OrderByDescending(x => x.Length))
                        Directory.Delete(d, false);

                    Directory.Delete(t, false);
                }
                else if (File.Exists(t))
                {
                    File.Delete(t);
                }

                Log.Ok($"已删除快捷方式: {t}");
                count++;
            }
            catch (Exception ex)
            {
                Log.Warn($"删除快捷方式失败 {t}: {ex.Message}");
                failures.Add($"shortcut:{t}");
            }
        }

        return count;
    }
}
