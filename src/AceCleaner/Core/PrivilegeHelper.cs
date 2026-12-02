using System.Runtime.InteropServices;
using AceCleaner.Native;

namespace AceCleaner.Core;

/// <summary>
/// 令牌特权提升。ACE 的驱动 / 服务 / 目录归 TrustedInstaller 或 SYSTEM 所有，
/// 没有 SeTakeOwnership + SeRestore + SeDebug 三件套基本什么都动不了。
/// </summary>
public static class PrivilegeHelper
{
    private static readonly string[] RequiredPrivileges =
    {
        "SeDebugPrivilege",           // 打开并终止他人进程
        "SeTakeOwnershipPrivilege",   // 夺取文件/注册表项所有权
        "SeRestorePrivilege",         // 绕过 ACL 写入
        "SeBackupPrivilege",          // 绕过 ACL 读取
        "SeLoadDriverPrivilege",      // 加载/卸载驱动服务
        "SeSecurityPrivilege",        // 修改 SACL
    };

    private static readonly List<string> _enabled = new();

    public static IReadOnlyList<string> EnabledPrivileges => _enabled;

    public static void EnableAll()
    {
        _enabled.Clear();

        if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_ADJUST_PRIVILEGES | NativeMethods.TOKEN_QUERY, out var token))
        {
            Log.Error($"OpenProcessToken 失败: {Marshal.GetLastWin32Error()}");
            return;
        }

        try
        {
            foreach (var name in RequiredPrivileges)
            {
                if (EnableOne(token, name))
                {
                    _enabled.Add(name);
                    Log.Ok($"特权已启用: {name}");
                }
                else
                {
                    Log.Warn($"特权不可用: {name} (err={Marshal.GetLastWin32Error()})");
                }
            }
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }

    private static bool EnableOne(IntPtr token, string name)
    {
        if (!NativeMethods.LookupPrivilegeValue(null, name, out var luid))
            return false;

        var tp = new NativeMethods.TOKEN_PRIVILEGES
        {
            PrivilegeCount = 1,
            Privileges = new NativeMethods.LUID_AND_ATTRIBUTES
            {
                Luid = luid,
                Attributes = NativeMethods.SE_PRIVILEGE_ENABLED,
            },
        };

        if (!NativeMethods.AdjustTokenPrivileges(token, false, ref tp,
                (uint)Marshal.SizeOf<NativeMethods.TOKEN_PRIVILEGES>(), IntPtr.Zero, IntPtr.Zero))
            return false;

        // AdjustTokenPrivileges 即使成功也可能什么都没改，必须查 LastError
        return Marshal.GetLastWin32Error() == 0;
    }

    /// <summary>尝试临时禁用特权（用于还原现场）。</summary>
    public static void Disable(string name)
    {
        if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_ADJUST_PRIVILEGES | NativeMethods.TOKEN_QUERY, out var token))
            return;

        try
        {
            if (!NativeMethods.LookupPrivilegeValue(null, name, out var luid)) return;

            var tp = new NativeMethods.TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Privileges = new NativeMethods.LUID_AND_ATTRIBUTES { Luid = luid, Attributes = 0 },
            };
            NativeMethods.AdjustTokenPrivileges(token, false, ref tp,
                (uint)Marshal.SizeOf<NativeMethods.TOKEN_PRIVILEGES>(), IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }
}
