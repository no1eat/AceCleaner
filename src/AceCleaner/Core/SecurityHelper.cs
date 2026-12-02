using System.Runtime.InteropServices;
using AceCleaner.Native;

namespace AceCleaner.Core;

/// <summary>
/// 文件 / 目录的所有权与 DACL 修复。
/// ACE 目录多数属于 TrustedInstaller，直接 Delete 会 ACCESS_DENIED，
/// 必须先 TakeOwnership → 授予 Administrators 完全控制 → 清只读/系统属性 → 删除。
/// </summary>
public static class SecurityHelper
{
    private const string AdminSid = "S-1-5-32-544";     // BUILTIN\Administrators
    private const string SystemSid = "S-1-5-18";

    /// <summary>夺取所有权并授予 Administrators 完全控制。</summary>
    public static bool TakeOwnershipAndGrant(string path, bool isDirectory)
    {
        var ok = false;

        try
        {
            var objType = NativeMethods.SE_FILE_OBJECT;

            // Step 1: 设 owner 为 Administrators（需要 SeTakeOwnershipPrivilege 或 SeRestorePrivilege）
            if (NativeMethods.ConvertStringSidToSid(AdminSid, out var adminSidPtr))
            {
                try
                {
                    var rc = NativeMethods.SetNamedSecurityInfo(
                        path, objType, NativeMethods.OWNER_SECURITY_INFORMATION,
                        adminSidPtr, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

                    if (rc != 0)
                        Log.Warn($"{Path.GetFileName(path)}: 设置所有者失败 rc={rc}");
                }
                finally
                {
                    NativeMethods.LocalFree(adminSidPtr);
                }
            }

            // Step 2: 在现有 DACL 上追加一条 Administrators 全权（SET_ACCESS 语义用 GRANT_ACCESS 实现追加）
            if (NativeMethods.ConvertStringSidToSid(AdminSid, out var grantSidPtr))
            {
                try
                {
                    var ea = new NativeMethods.EXPLICIT_ACCESS
                    {
                        grfAccessPermissions = NativeMethods.FILE_ALL_ACCESS,
                        grfAccessMode = NativeMethods.GRANT_ACCESS,
                        grfInheritance = isDirectory ? 0x3u : 0u,   // CONTAINER_INHERIT | OBJECT_INHERIT
                        Trustee = new NativeMethods.TRUSTEE
                        {
                            pMultipleTrustee = IntPtr.Zero,
                            MultipleTrusteeOperation = 0,
                            TrusteeForm = NativeMethods.TRUSTEE_IS_SID,
                            TrusteeType = NativeMethods.TRUSTEE_IS_UNKNOWN,
                            ptstrName = grantSidPtr,
                        },
                    };

                    var entries = new[] { ea };
                    var rc = NativeMethods.GetNamedSecurityInfo(
                        path, objType, NativeMethods.DACL_SECURITY_INFORMATION,
                        out _, out _, out var oldDacl, out _, out _);

                    if (rc == 0)
                    {
                        if (NativeMethods.SetEntriesInAcl(1, entries, oldDacl, out var newDacl) == 0
                            && newDacl != IntPtr.Zero)
                        {
                            try
                            {
                                var rc2 = NativeMethods.SetNamedSecurityInfo(
                                    path, objType, NativeMethods.DACL_SECURITY_INFORMATION,
                                    IntPtr.Zero, IntPtr.Zero, newDacl, IntPtr.Zero);
                                ok = rc2 == 0;
                                if (!ok) Log.Warn($"{Path.GetFileName(path)}: 设置 DACL 失败 rc={rc2}");
                            }
                            finally
                            {
                                NativeMethods.LocalFree(newDacl);
                            }
                        }
                    }
                }
                finally
                {
                    NativeMethods.LocalFree(grantSidPtr);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"TakeOwnershipAndGrant({path}) 异常: {ex.Message}");
        }

        return ok;
    }

    /// <summary>清除 READONLY / HIDDEN / SYSTEM 属性（ACE 会给自己文件加标志）。</summary>
    public static void ClearFileAttributes(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            var mask = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;
            if ((attrs & mask) != 0)
            {
                File.SetAttributes(path, attrs & ~mask);
            }
        }
        catch
        {
            // 属性本来就设不上，忽略
        }
    }
}
