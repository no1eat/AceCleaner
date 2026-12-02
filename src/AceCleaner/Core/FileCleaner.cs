using System.Runtime.InteropServices;
using AceCleaner.Native;

namespace AceCleaner.Core;

public sealed class CleanTarget
{
    public string Path { get; init; } = "";
    public bool IsDirectory { get; init; }
    public string Source { get; init; } = "";
    public long TotalBytes { get; set; }
    public int FileCount { get; set; }
    public int DeletedFiles { get; set; }
    public int FailedFiles { get; set; }
    public bool PendingReboot { get; set; }
    /// <summary>本次清理是否保留了官方卸载器（导致目标未被完全删除）。</summary>
    public bool Preserved { get; set; }

    public string SizeText => TotalBytes switch
    {
        < 1024 => $"{TotalBytes} B",
        < 1024 * 1024 => $"{TotalBytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{TotalBytes / 1024.0 / 1024:F2} MB",
        _ => $"{TotalBytes / 1024.0 / 1024 / 1024:F2} GB",
    };
}

public static class FileCleaner
{
    /// <summary>
    /// 扫描所有 ACE 落点。deepGameScan=true 时会全盘（固定磁盘）扫描游戏目录，
    /// 耗时可能数十秒，建议放到后台线程。
    /// </summary>
    public static List<CleanTarget> Scan(bool deepGameScan, Action<string>? progress = null)
    {
        var targets = new List<CleanTarget>();

        // 1) 系统已知目录（本程序写死的白名单路径，不再依赖内容特征，
        //    但仍要求非空 + 未被排除表命中）
        foreach (var dir in AceCatalog.KnownDirectories())
        {
            if (!Directory.Exists(dir)) continue;
            if (AceCatalog.IsExcluded(dir)) continue;

            bool hasContent;
            try
            {
                hasContent = Directory.EnumerateFileSystemEntries(dir).Any();
            }
            catch
            {
                hasContent = false;
            }

            if (!hasContent)
            {
                progress?.Invoke($"跳过空目录: {dir}");
                continue;
            }

            targets.Add(BuildTarget(dir, true, "系统路径"));
        }

        // 2) 驱动目录下的具体 .sys
        var drvDir = AceCatalog.DriverDirectory();
        if (drvDir is not null && Directory.Exists(drvDir))
        {
            foreach (var sys in Directory.EnumerateFiles(drvDir, "*.sys"))
            {
                var name = Path.GetFileName(sys);
                if (!AceCatalog.IsDriverName(name)) continue;
                targets.Add(BuildTarget(sys, false, "内核驱动"));
            }
        }

        // 3) 游戏目录深扫
        if (deepGameScan)
        {
            progress?.Invoke("开始全盘扫描游戏目录（可能需要 10~60 秒）...");
            foreach (var dir in ScanGameDirectories(progress))
            {
                if (targets.Any(t => string.Equals(t.Path, dir, StringComparison.OrdinalIgnoreCase)))
                    continue;
                targets.Add(BuildTarget(dir, true, "游戏目录"));
            }
        }

        return targets;
    }

    private static CleanTarget BuildTarget(string path, bool isDir, string source)
    {
        var t = new CleanTarget { Path = path, IsDirectory = isDir, Source = source };

        try
        {
            if (isDir)
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        t.TotalBytes += new FileInfo(f).Length;
                        t.FileCount++;
                    }
                    catch { /* 无权限跳过 */ }
                }
            }
            else
            {
                t.TotalBytes = new FileInfo(path).Length;
                t.FileCount = 1;
            }
        }
        catch
        {
            // 目录无法访问
        }

        return t;
    }

    /// <summary>全盘搜索叶子名为 ACE 特征目录名的文件夹，且必须通过内容校验。</summary>
    private static IEnumerable<string> ScanGameDirectories(Action<string>? progress)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;

            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 5,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                ReturnSpecialDirectories = false,
            };

            IEnumerable<string> dirs;
            try
            {
                dirs = Directory.EnumerateDirectories(drive.RootDirectory.FullName, "*", opts);
            }
            catch
            {
                continue;
            }

            var enumerator = dirs.GetEnumerator();
            while (true)
            {
                string? current = null;
                try
                {
                    if (!enumerator.MoveNext()) break;
                    current = enumerator.Current;
                }
                catch
                {
                    continue;
                }

                var leaf = Path.GetFileName(current);
                var nameHit = false;
                foreach (var n in AceCatalog.DirectoryNames)
                {
                    if (string.Equals(n, leaf, StringComparison.OrdinalIgnoreCase)) { nameHit = true; break; }
                }
                if (!nameHit) continue;

                if (!AceCatalog.LooksLikeAceFolder(current)) continue;

                progress?.Invoke($"发现 ACE 目录: {current}");
                yield return current;
            }
        }
    }

    // ══════════════════ 删除 ══════════════════

    /// <summary>删除一个目标。返回是否完全成功（false 可能已登记重启删除，或保留了卸载器）。</summary>
    public static bool Delete(CleanTarget target, bool dryRun, bool preserveUninstaller = true)
    {
        if (!IsSafeToDelete(target.Path))
        {
            Log.Error($"安全检查未通过，拒绝删除: {target.Path}");
            return false;
        }

        Log.Info($"{(dryRun ? "[演练] " : "")}删除 {target.Source}: {target.Path} ({target.SizeText}, {target.FileCount} 文件)");

        if (dryRun)
        {
            // 演练模式也把保留项列出来，方便确认保护规则生效
            if (target.IsDirectory && preserveUninstaller)
            {
                try
                {
                    var kept = Directory
                        .EnumerateFiles(target.Path, "*", SearchOption.AllDirectories)
                        .Where(f => AceCatalog.IsPreservedFile(Path.GetFileName(f)))
                        .ToList();

                    foreach (var k in kept)
                        Log.Info($"  [演练] 将保留: {k}");

                    if (kept.Count > 0) target.Preserved = true;
                }
                catch
                {
                    // 无权限枚举，忽略
                }
            }
            return true;
        }

        if (target.IsDirectory)
            return DeleteDirectoryTree(target, preserveUninstaller);

        return DeleteSingleFile(target, target.Path, preserveUninstaller);
    }

    private static bool DeleteDirectoryTree(CleanTarget target, bool preserve)
    {
        var pendingReboot = new List<string>();

        // 先修顶层权限
        SecurityHelper.TakeOwnershipAndGrant(target.Path, true);
        SecurityHelper.ClearFileAttributes(target.Path);

        // 从内向外：先文件，再子目录
        var files = new List<string>();
        var dirs = new List<string>();

        try
        {
            files.AddRange(Directory.EnumerateFiles(target.Path, "*", SearchOption.AllDirectories));
            dirs.AddRange(Directory.EnumerateDirectories(target.Path, "*", SearchOption.AllDirectories));
        }
        catch (Exception ex)
        {
            Log.Warn($"枚举 {target.Path} 部分失败: {ex.Message}");
        }

        foreach (var f in files)
        {
            DeleteSingleFile(target, f, preserve);
        }

        dirs.Sort((a, b) => b.Length.CompareTo(a.Length));   // 深度优先倒序
        foreach (var d in dirs)
        {
            TryDeleteDirectory(d, target, preserve);
        }

        return TryDeleteDirectory(target.Path, target, preserve, isRoot: true);
    }

    /// <summary>
    /// 删除目录。若目录内只剩保留文件（官方卸载器），则跳过删除并记为「保留」，
    /// 避免卸载器失去落脚点导致「应用和功能」里的卸载项变成死链。
    /// </summary>
    private static bool TryDeleteDirectory(string dir, CleanTarget target, bool preserve, bool isRoot = false)
    {
        try
        {
            SecureDirectoryForDelete(dir);

            if (Directory.EnumerateFileSystemEntries(dir).Any())
            {
                var left = Directory.EnumerateFileSystemEntries(dir)
                    .Select(Path.GetFileName)
                    .ToArray();

                if (isRoot)
                {
                    Log.Info($"保留目录（内含官方卸载器）: {dir}");
                    Log.Info($"  剩余: {string.Join(", ", left)}");
                }
                else
                {
                    Log.Warn($"目录非空，跳过删除: {dir}（剩余 {string.Join(", ", left)}）");
                }

                target.Preserved = true;
                return false;
            }

            Directory.Delete(dir, false);
            if (isRoot) Log.Ok($"目录已删除: {dir}");
            return true;
        }
        catch (Exception ex)
        {
            RegisterDeleteOnReboot(dir, ex, target);
            return false;
        }
    }

    private static void SecureDirectoryForDelete(string dir)
    {
        try
        {
            SecurityHelper.TakeOwnershipAndGrant(dir, true);
            var attrs = File.GetAttributes(dir);
            File.SetAttributes(dir, attrs & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System));
        }
        catch
        {
            // 尽力而为
        }
    }

    private static bool DeleteSingleFile(CleanTarget target, string file, bool preserve)
    {
        // 官方卸载器保留，不动（深度卸载时 preserve=false）
        if (preserve && AceCatalog.IsPreservedFile(Path.GetFileName(file)))
        {
            target.Preserved = true;
            return true;
        }

        try
        {
            if (!File.Exists(file))
            {
                target.DeletedFiles++;
                return true;
            }

            SecurityHelper.ClearFileAttributes(file);
            SecurityHelper.TakeOwnershipAndGrant(file, false);

            File.Delete(file);
            target.DeletedFiles++;

            if (target.DeletedFiles % 20 == 0)
                Log.Info($"  ... 已删除 {target.DeletedFiles}/{target.FileCount}");
            return true;
        }
        catch (Exception ex)
        {
            // 文件被句柄占用 / 延迟删除
            if (NativeMethods.MoveFileEx(file, null, NativeMethods.MOVEFILE_DELAY_UNTIL_REBOOT))
            {
                target.FailedFiles++;
                target.PendingReboot = true;
                Log.Warn($"占用中，已登记重启后删除: {Path.GetFileName(file)}");
            }
            else
            {
                target.FailedFiles++;
                Log.Warn($"删除失败 {Path.GetFileName(file)}: {ex.Message}");
            }
            return false;
        }
    }

    private static void RegisterDeleteOnReboot(string path, Exception ex, CleanTarget target)
    {
        target.PendingReboot = true;
        if (NativeMethods.MoveFileEx(path, null, NativeMethods.MOVEFILE_DELAY_UNTIL_REBOOT))
            Log.Warn($"已登记重启后删除目录: {path} ({ex.Message})");
        else
            Log.Error($"登记重启删除失败 {path}: {ex.Message} err={Marshal.GetLastWin32Error()}");
    }

    // ══════════════════ 安全校验 ══════════════════

    private static readonly string[] ForbiddenRoots =
    {
        @"C:\", @"D:\", @"E:\", @"F:\",
        @"C:\Windows", @"C:\Windows\System32", @"C:\Windows\SysWOW64",
        @"C:\Windows\System32\drivers",
        @"C:\Program Files", @"C:\Program Files (x86)",
        @"C:\ProgramData", @"C:\Users",
    };

    /// <summary>
    /// 三重白名单：不能是盘符根/系统关键目录；必须命中 ACE 路径特征；
    /// 单文件必须是 .sys 且在驱动目录，或位于已确认的 ACE 目录内。
    /// </summary>
    public static bool IsSafeToDelete(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        var full = Path.GetFullPath(path).TrimEnd('\\', '/');
        if (full.Length < 6) return false;

        foreach (var root in ForbiddenRoots)
        {
            if (string.Equals(full, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                Log.Error($"禁止删除受保护根路径: {full}");
                return false;
            }
        }

        if (!AceCatalog.PathLooksLikeAce(full) && !AceCatalog.IsDriverName(Path.GetFileName(full)))
        {
            Log.Error($"路径不含 ACE 特征，拒绝: {full}");
            return false;
        }

        // 驱动单文件：必须直接在 drivers 目录下
        if (File.Exists(full) || Path.GetExtension(full).Equals(".sys", StringComparison.OrdinalIgnoreCase))
        {
            var drvDir = AceCatalog.DriverDirectory();
            if (drvDir is not null && string.Equals(Path.GetDirectoryName(full), drvDir, StringComparison.OrdinalIgnoreCase))
                return AceCatalog.IsDriverName(Path.GetFileName(full));
        }

        return true;
    }
}
