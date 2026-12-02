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
    /// 扫描所有 ACE 落点。
    /// services / processes 传入后，会从它们的映像路径反推安装目录，
    /// 从而覆盖「ACE 随游戏安装在非系统盘」的场景，无需启用全盘扫描。
    /// deepGameScan=true 时会额外全盘（固定磁盘）扫描游戏目录，耗时可能数十秒。
    /// </summary>
    public static List<CleanTarget> Scan(
        bool deepGameScan,
        IEnumerable<AceService>? services = null,
        IEnumerable<AceProcess>? processes = null,
        Action<string>? progress = null)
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

        // 2) 从服务 / 进程映像路径反推安装目录。
        // 服务注册项的 ImagePath 是绝对路径，与盘符无关 —— 比全盘扫描更精准，
        // 且是零成本（纯字符串处理），能覆盖「ACE 随游戏装在 D/E 盘」的场景。
        foreach (var inferred in InferTargets(services, processes))
        {
            // 反推常会产出已知目录的子路径（如 ...\AntiCheatExpert\SGuard），必须按包含关系去重，
            // 否则同一批文件会被重复统计与重复删除
            if (IsCoveredByExisting(targets, inferred)) continue;

            if (File.Exists(inferred))
            {
                targets.Add(BuildTarget(inferred, false, "服务反推"));
            }
            else if (Directory.Exists(inferred))
            {
                progress?.Invoke($"从映像路径反推安装目录: {inferred}");
                targets.Add(BuildTarget(inferred, true, "服务反推"));
            }
        }

        // 3) 驱动目录下的具体 .sys
        var drvDir = AceCatalog.DriverDirectory();
        if (drvDir is not null && Directory.Exists(drvDir))
        {
            foreach (var sys in Directory.EnumerateFiles(drvDir, "*.sys"))
            {
                var name = Path.GetFileName(sys);
                if (!AceCatalog.IsDriverName(name)) continue;

                // 反推阶段可能已把同一个 .sys 加进来（ace-game.sys 就是这样），此处去重
                if (IsCoveredByExisting(targets, sys)) continue;

                targets.Add(BuildTarget(sys, false, "内核驱动"));
            }
        }

        // 4) 游戏目录深扫
        if (deepGameScan)
        {
            progress?.Invoke("开始全盘扫描游戏目录（可能需要 10~60 秒）...");
            foreach (var dir in ScanGameDirectories(progress))
            {
                if (IsCoveredByExisting(targets, dir))
                    continue;
                targets.Add(BuildTarget(dir, true, "游戏目录"));
            }
        }

        return targets;
    }

    // ══════════════════ 映像路径反推 ══════════════════

    private static readonly string[] AceRootDirNames =
    {
        "AntiCheatExpert", "ACEGuard", "SGuard",
    };

    /// <summary>汇总服务与进程映像路径反推出的目标（ACE 根目录，或单个 .sys 文件）。</summary>
    private static IEnumerable<string> InferTargets(
        IEnumerable<AceService>? services, IEnumerable<AceProcess>? processes)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (services is not null)
        {
            foreach (var svc in services)
            {
                foreach (var p in InferFromImagePath(svc.ImagePath))
                {
                    if (seen.Add(p)) yield return p;
                }
            }
        }

        if (processes is not null)
        {
            foreach (var proc in processes)
            {
                foreach (var p in InferFromImagePath(proc.Path))
                {
                    if (seen.Add(p)) yield return p;
                }
            }
        }
    }

    /// <summary>
    /// 从映像路径推导 ACE 根目录。
    /// 可执行文件取所在安装目录；驱动文件也优先取整个安装目录（非系统盘的 ACE 目录要一并清理），
    /// 只有位于系统 drivers 目录下的驱动才交给主流程第 3 步统一处理。
    /// </summary>
    private static IEnumerable<string> InferFromImagePath(string? rawPath)
    {
        var path = NormalizeImagePath(rawPath);
        if (string.IsNullOrEmpty(path)) yield break;

        var dir = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir)) yield break;

        var isSys = path.EndsWith(".sys", StringComparison.OrdinalIgnoreCase);

        // 系统 drivers 目录下的驱动：主流程第 3 步会按 .sys 白名单逐个处理
        if (isSys)
        {
            var drvDir = AceCatalog.DriverDirectory();
            if (drvDir is not null && string.Equals(dir, drvDir, StringComparison.OrdinalIgnoreCase))
                yield break;
        }

        // 向上找 ACE 根目录
        var root = FindAceRoot(dir);
        if (root is not null)
        {
            yield return root;
            yield break;
        }

        // 找不到根目录时，仅把存在的 .sys 作为单文件目标
        if (isSys && File.Exists(path))
            yield return path;
    }

    /// <summary>
    /// 从给定目录向上最多 6 层，返回**最上层**的 ACE 根目录。
    /// 必须取最上层：ACE 5.x 的路径形如 AntiCheatExpert\SGuard\x64\SGuardSvc64.exe，
    /// 停在 SGuard 会漏掉同级的 ACE-BASE.sys 等文件。
    /// </summary>
    private static string? FindAceRoot(string? startDir)
    {
        var dir = startDir;
        string? best = null;

        for (var depth = 0; depth < 6 && !string.IsNullOrEmpty(dir); depth++)
        {
            var leaf = Path.GetFileName(dir);

            foreach (var name in AceRootDirNames)
            {
                if (string.Equals(name, leaf, StringComparison.OrdinalIgnoreCase))
                {
                    best = dir;   // 记录后继续向上，最终取最外层
                    break;
                }
            }

            dir = Path.GetDirectoryName(dir);
        }

        return best;
    }

    /// <summary>
    /// 规范化 ImagePath：去引号、去 \??\ 与 \SystemRoot\ 前缀、补全相对路径。
    /// 例：\??\D:\Games\X\AntiCheatExpert\ACE-BASE.sys → D:\Games\X\AntiCheatExpert\ACE-BASE.sys
    ///     \SystemRoot\System32\drivers\ace-game.sys → %Windows%\System32\drivers\ace-game.sys
    /// </summary>
    private static string? NormalizeImagePath(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return null;

        var p = imagePath.Trim().Trim('"')
            .Replace(@"\??\", "", StringComparison.OrdinalIgnoreCase)
            .Replace(@"\SystemRoot\", "", StringComparison.OrdinalIgnoreCase);

        if (!Path.IsPathRooted(p))
        {
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrEmpty(win)) return null;
            p = Path.Combine(win, p);
        }

        return p;
    }

    /// <summary>
    /// 判定路径是否已被现有目标覆盖：完全相同，或位于某个目录目标之下。
    /// 反推与全盘扫描都很容易和已知目录产生重叠目标（例如反推出 ...\AntiCheatExpert\SGuard，
    /// 而 ...\AntiCheatExpert 已经在列表里），不去重会导致体积虚增、同一批文件被重复删除。
    /// </summary>
    private static bool IsCoveredByExisting(IReadOnlyCollection<CleanTarget> targets, string path)
    {
        foreach (var t in targets)
        {
            if (string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase)) return true;
            if (!t.IsDirectory) continue;

            var prefix = t.Path.TrimEnd('\\') + "\\";
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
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
                // 文件已被先行流程删除，不算本次删除数，避免虚增统计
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
