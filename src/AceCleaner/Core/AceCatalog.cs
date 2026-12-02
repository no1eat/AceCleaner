namespace AceCleaner.Core;

/// <summary>
/// ACE / AntiCheatExpert / SGuard 家族的特征库。
/// 命名规则随 ACE 版本变化，所以匹配一律走"名单 + 路径特征词"双轨，
/// 避免只靠固定文件名导致新版漏杀。
/// </summary>
public static class AceCatalog
{
    // ── 用户态进程 ────────────────────────────────────────────────
    public static readonly string[] ProcessNames =
    {
        // SGuard 系（ACE 5.x 之后的主力）
        "SGuard64.exe",
        "SGuardSvc64.exe",
        "SGuardSvc.exe",
        "SGuard.exe",
        "SGuardUpdate.exe",
        "SGuardUpdate64.exe",
        "SGuardHelper64.exe",
        "SGuardHelper.exe",
        // ACE-Guard 系（ACE 4.x / 部分代理游戏）
        "ACE-Guard Client.exe",
        "ACE-Guard Client 64.exe",
        "ACE-Guard.exe",
        "ACEGuard.exe",
        "ACE-Tray.exe",
        "ACEService.exe",
        "ACECenter.exe",
        "ACEHelper.exe",
        "ACE-BASE.exe",
        "ACE-BASE64.exe",
        // 通用名
        "AntiCheatExpert.exe",
        "AntiCheatExpertService.exe",
        "AntiCheatExpert64.exe",
        "ACEGameHelper.exe",
        "ACESysInfo.exe",
    };

    // ── 路径特征词（进程映像路径 / 目录路径 命中即认为相关）─────────
    // 注意：不要放 "\ACE\" 这种过短特征，会误伤 D:\ACE\ 之类普通目录
    public static readonly string[] PathHints =
    {
        @"\AntiCheatExpert",
        @"\ACEGuard\",
        @"\SGuard\",
        @"\SGuard64\",
        "ACE-Guard",
    };

    // ── 服务名 / 驱动服务名的**前缀**白名单（StartsWith 匹配）──────
    // 用前缀而非 Contains：ACE-CORE102706.sys 这类带版本号后缀的也能覆盖，
    // 同时不会把 EAAntiCheat / EasyAntiCheat 拉进来。
    public static readonly string[] ServiceNamePrefixes =
    {
        "ACE-BASE", "ACE-BOOT", "ACE-CORE", "ACE-SSC", "ACE-GAME", "ace-game",
        "ACE-ADVT", "ACE-HOOK", "ACE-DRV", "ACE-SERVICE", "ACE-Tray",
        "ACEHelper", "ACECenter", "ACEGuard",
        "AntiCheatExpert",
        "SGuard",
    };

    // ── 其他反作弊排除表（宁可漏杀也不能误杀）─────────────────────
    public static readonly string[] ServiceExcludeHints =
    {
        "EasyAntiCheat", "EAAntiCheat", "eaanticheat", "EABackgroundService",
        "BattlEye", "BEService", "Vanguard", "vgc", "vgk",
        "GameGuard", "XIGNCODE", "mhyprot", "nProtect", "PnkBstr",
    };

    // ── 内核驱动文件名（精确）───────────────────────────────────
    public static readonly string[] DriverFileNames =
    {
        "ACE-BASE.sys",
        "ACE-BASE64.sys",
        "ACE-BOOT.sys",
        "ACE-GAME.sys",
        "ACE-GAME64.sys",
        "ACE-Skill.sys",
        "ACE-SKILL64.sys",
        "ACE-SSC-DRV64.sys",
        "SGuard.sys",
        "SGuard64.sys",
        "AntiCheatExpert.sys",
        "ACEDriver.sys",
    };

    // ── 驱动文件名前缀（ACE-CORE102706.sys 这类带版本号的）───────
    public static readonly string[] DriverNamePrefixes =
    {
        "ace-base", "ace-boot", "ace-core", "ace-ssc", "ace-game",
        "ace-skill", "ace-advt", "ace-hook", "ace-drv",
        "sguard", "anticheatexpert", "acedriver",
    };

    // ── 目录名（用于全盘/游戏目录扫描时的叶子名匹配）─────────────
    public static readonly string[] DirectoryNames =
    {
        "AntiCheatExpert",
        "ACEGuard",
        "SGuard",
    };

    // ── 清理时**保留**的文件 ────────────────────────────────────
    // 官方卸载器留着，方便之后从「应用和功能」里收尾清理服务注册项与应用列表条目。
    public static readonly string[] PreservedFileNames =
    {
        "Uninstaller.exe",
        "uninstall.exe",
        "Uninstall.exe",
        "Uninstaller.dat",
    };

    public static bool IsPreservedFile(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        foreach (var n in PreservedFileNames)
        {
            if (string.Equals(n, fileName, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>目录内是否只剩保留文件（此时不删目录，避免卸载器失去落脚点）。</summary>
    public static bool IsOnlyPreserved(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;

            var entries = Directory.EnumerateFileSystemEntries(dir).ToList();
            if (entries.Count == 0) return false;

            foreach (var e in entries)
            {
                if (Directory.Exists(e)) return false;
                if (!IsPreservedFile(Path.GetFileName(e))) return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>判定一个文件夹是否确实是 ACE 目录（防误删同名目录）。</summary>
    public static bool LooksLikeAceFolder(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;

            foreach (var marker in new[]
                     {
                         "SGuard64.exe", "SGuardSvc64.exe", "ACE-Guard Client.exe",
                         "ACE-Service64.exe", "ACE-Service.exe", "ACE-BOOT.sys",
                         "ACE-BASE.sys", "ACE-GAME.sys", "SGuard64.sys",
                         "AntiCheatExpert.ini", "ACE.ini",
                     })
            {
                if (File.Exists(Path.Combine(dir, marker))) return true;
            }

            // 兜底：目录内任意 .sys 文件名带 ACE/SGuard
            foreach (var sys in Directory.EnumerateFiles(dir, "*.sys", SearchOption.TopDirectoryOnly))
            {
                if (IsDriverName(Path.GetFileName(sys))) return true;
            }

            // 再兜底：子目录里有 x64\SGuard 结构（ACE 5.x 布局）
            var sguardDir = Path.Combine(dir, "SGuard");
            if (Directory.Exists(sguardDir)) return true;
        }
        catch
        {
            // 无权限 / 路径失效
        }
        return false;
    }

    public static bool IsProcessName(string exeName)
    {
        foreach (var n in ProcessNames)
        {
            if (string.Equals(n, exeName, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static bool IsDriverName(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        if (!fileName.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)) return false;

        foreach (var n in DriverFileNames)
        {
            if (string.Equals(n, fileName, StringComparison.OrdinalIgnoreCase)) return true;
        }

        foreach (var prefix in DriverNamePrefixes)
        {
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    public static bool PathLooksLikeAce(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        foreach (var h in PathHints)
        {
            if (path.Contains(h, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>是否属于必须排除的其他反作弊（EAC / BattlEye / Vanguard 等）。</summary>
    public static bool IsExcluded(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var h in ServiceExcludeHints)
        {
            if (text.Contains(h, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static bool ServiceNameLooksLikeAce(string serviceName)
    {
        if (string.IsNullOrEmpty(serviceName)) return false;
        if (IsExcluded(serviceName)) return false;

        foreach (var prefix in ServiceNamePrefixes)
        {
            if (serviceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>系统级已知 ACE 文件/目录落点。</summary>
    public static IEnumerable<string> KnownDirectories()
    {
        var pf   = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pd   = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var lad  = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var ad   = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var win  = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        if (!string.IsNullOrEmpty(pf))   yield return Path.Combine(pf, "AntiCheatExpert");
        if (!string.IsNullOrEmpty(pf86)) yield return Path.Combine(pf86, "AntiCheatExpert");
        if (!string.IsNullOrEmpty(pd))   yield return Path.Combine(pd, "AntiCheatExpert");
        if (!string.IsNullOrEmpty(lad))  yield return Path.Combine(lad, "AntiCheatExpert");
        if (!string.IsNullOrEmpty(ad))   yield return Path.Combine(ad, "AntiCheatExpert");

        // 部分版本落在 Program Files\Common Files 下
        if (!string.IsNullOrEmpty(pf))
        {
            yield return Path.Combine(pf, "Common Files", "AntiCheatExpert");
            yield return Path.Combine(pf, "ACE");
            yield return Path.Combine(pf, "ACEGuard");
        }
        if (!string.IsNullOrEmpty(win))
        {
            yield return Path.Combine(win, "System32", "AntiCheatExpert");
            yield return Path.Combine(win, "SysWOW64", "AntiCheatExpert");
        }
    }

    /// <summary>驱动目录（只用于匹配具体 .sys 文件，绝不对整个目录做删除）。</summary>
    public static string? DriverDirectory()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return string.IsNullOrEmpty(win) ? null : Path.Combine(win, "System32", "drivers");
    }
}
