using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using AceCleaner.Native;
using Microsoft.Win32;

namespace AceCleaner.Core;

public sealed class AceService
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string ImagePath { get; init; } = "";
    public uint Type { get; init; }
    public uint Start { get; init; }
    public bool IsDriver => (Type & 0x0F) == NativeMethods.SERVICE_KERNEL_DRIVER
                            || (Type & 0x0F) == NativeMethods.SERVICE_FILE_SYSTEM_DRIVER;

    public string KindText => IsDriver ? "内核驱动" : "用户态服务";

    public string StartText => Start switch
    {
        0 => "Boot",
        1 => "System",
        2 => "Auto",
        3 => "Demand",
        4 => "Disabled",
        _ => Start.ToString(),
    };
}

public static class ServiceHelper
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";

    /// <summary>从注册表枚举所有服务，按 ACE 特征词过滤。</summary>
    public static List<AceService> Scan()
    {
        var result = new List<AceService>();

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(ServicesKey);
            if (root is null) return result;

            foreach (var name in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(name);
                if (k is null) continue;

                var imagePath = k.GetValue("ImagePath") as string ?? "";
                var displayName = k.GetValue("DisplayName") as string ?? "";
                var type = ToUInt(k.GetValue("Type"), 0);
                var start = ToUInt(k.GetValue("Start"), 4);

                // 先排除其他反作弊厂商（EAC / BattlEye / Vanguard / GameGuard ...），
                // 再按「服务名前缀 + 映像路径特征 + 驱动文件名」三重判定。
                if (AceCatalog.IsExcluded(name) || AceCatalog.IsExcluded(imagePath)
                    || AceCatalog.IsExcluded(displayName))
                    continue;

                // ImagePath 可能带 \??\ 或 \SystemRoot\ 前缀，取纯文件名后走驱动白名单，
                // 这样 ACE-ADVT 这类没出现在服务名白名单里的驱动也能命中。
                var imageFile = Path.GetFileName(
                    imagePath.Replace(@"\??\", "").Replace(@"\SystemRoot\", "").Trim('"'));

                var hit = AceCatalog.ServiceNameLooksLikeAce(name)
                          || AceCatalog.PathLooksLikeAce(imagePath)
                          || AceCatalog.ServiceNameLooksLikeAce(displayName)
                          || AceCatalog.IsDriverName(imageFile);

                if (!hit) continue;

                result.Add(new AceService
                {
                    Name = name,
                    DisplayName = displayName,
                    ImagePath = imagePath,
                    Type = type,
                    Start = start,
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error($"枚举服务失败: {ex.Message}");
        }

        return result.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static uint ToUInt(object? v, uint fallback)
    {
        try
        {
            return v switch
            {
                null => fallback,
                int i => (uint)i,
                uint u => u,
                string s => uint.TryParse(s, out var r) ? r : fallback,
                _ => fallback,
            };
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>把服务启动类型改成 Disabled，防止杀进程后被立刻拉起。</summary>
    public static bool Disable(AceService svc)
    {
        var h = OpenForControl(svc.Name, NativeMethods.SERVICE_CHANGE_CONFIG);
        if (h == IntPtr.Zero)
        {
            if (!RepairServiceAcl(svc.Name)) return false;
            h = OpenForControl(svc.Name, NativeMethods.SERVICE_CHANGE_CONFIG);
            if (h == IntPtr.Zero) return false;
        }

        try
        {
            var ok = NativeMethods.ChangeServiceConfig(
                h, NativeMethods.SERVICE_NO_CHANGE, NativeMethods.SERVICE_DISABLED,
                NativeMethods.SERVICE_NO_CHANGE, null, null, IntPtr.Zero,
                null, null, null, null);

            if (ok)
            {
                Log.Ok($"服务 {svc.Name} 已设为 Disabled");
                if (svc.Start is 0 or 1 && svc.IsDriver)
                    Log.Warn($"  {svc.Name} 为 {svc.StartText} 启动驱动，需重启后才会真正停止加载");
            }
            else
            {
                Log.Warn($"服务 {svc.Name} 设置 Disabled 失败 err={Marshal.GetLastWin32Error()}");
            }
            return ok;
        }
        finally
        {
            NativeMethods.CloseHandle(h);
        }
    }

    /// <summary>停止服务 / 卸载驱动。返回是否已处于 STOPPED。</summary>
    public static bool Stop(AceService svc, int waitMs = 8000)
    {
        var h = OpenForControl(svc.Name,
            NativeMethods.SERVICE_STOP | NativeMethods.SERVICE_QUERY_STATUS);
        if (h == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            Log.Warn($"打开服务 {svc.Name} 失败 err={err}");
            // 1051 = 服务未安装 / 1060 = 不存在
            return err is 1060 or 1051;
        }

        try
        {
            var status = new NativeMethods.SERVICE_STATUS();
            NativeMethods.QueryServiceStatus(h, ref status);
            if (status.dwCurrentState == NativeMethods.SERVICE_STOPPED)
            {
                Log.Info($"服务 {svc.Name} 已停止");
                return true;
            }

            if (!NativeMethods.ControlService(h, NativeMethods.SERVICE_CONTROL_STOP, ref status))
            {
                var err = Marshal.GetLastWin32Error();
                Log.Warn($"停止服务 {svc.Name} 被拒绝 err={err}");
                return false;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < waitMs)
            {
                Thread.Sleep(200);
                if (!NativeMethods.QueryServiceStatus(h, ref status)) break;
                if (status.dwCurrentState == NativeMethods.SERVICE_STOPPED)
                {
                    Log.Ok($"服务 {svc.Name} 已停止");
                    return true;
                }
            }

            Log.Warn($"服务 {svc.Name} 停止超时");
            return false;
        }
        finally
        {
            NativeMethods.CloseHandle(h);
        }
    }

    /// <summary>删除服务注册项（重启后彻底消失）。</summary>
    public static bool Delete(AceService svc)
    {
        var h = OpenForControl(svc.Name, NativeMethods.DELETE);
        if (h == IntPtr.Zero)
        {
            if (!RepairServiceAcl(svc.Name)) return false;
            h = OpenForControl(svc.Name, NativeMethods.DELETE);
            if (h == IntPtr.Zero) return false;
        }

        try
        {
            var ok = NativeMethods.DeleteService(h);
            if (ok) Log.Ok($"服务 {svc.Name} 已标记删除");
            else Log.Warn($"删除服务 {svc.Name} 失败 err={Marshal.GetLastWin32Error()}");
            return ok;
        }
        finally
        {
            NativeMethods.CloseHandle(h);
        }
    }

    /// <summary>还原：把 ACE 服务改回 Demand Start（用于"还原现场"按钮）。</summary>
    public static bool RestoreAutoStart(AceService svc)
    {
        var h = OpenForControl(svc.Name, NativeMethods.SERVICE_CHANGE_CONFIG);
        if (h == IntPtr.Zero) return false;

        try
        {
            var ok = NativeMethods.ChangeServiceConfig(
                h, NativeMethods.SERVICE_NO_CHANGE, NativeMethods.SERVICE_DEMAND_START,
                NativeMethods.SERVICE_NO_CHANGE, null, null, IntPtr.Zero,
                null, null, null, null);
            if (ok) Log.Ok($"服务 {svc.Name} 已还原为 Demand Start");
            return ok;
        }
        finally
        {
            NativeMethods.CloseHandle(h);
        }
    }

    private static IntPtr OpenForControl(string name, uint access)
    {
        var scm = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return IntPtr.Zero;

        try
        {
            return NativeMethods.OpenService(scm, name, access | NativeMethods.SERVICE_QUERY_CONFIG);
        }
        finally
        {
            NativeMethods.CloseHandle(scm);
        }
    }

    /// <summary>
    /// ACE 的部分服务注册项 ACL 只给 SYSTEM 完全控制。
    /// 这里直接改注册表项所有权 + 追加 Administrators 全权。
    /// </summary>
    public static bool RepairServiceAcl(string serviceName)
    {
        var path = $@"{ServicesKey}\{serviceName}";
        try
        {
            var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            using var key = Registry.LocalMachine.OpenSubKey(
                path,
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                RegistryRights.TakeOwnership | RegistryRights.ChangePermissions |
                RegistryRights.ReadPermissions | RegistryRights.SetValue);

            if (key is null) return false;

            var sec = key.GetAccessControl(AccessControlSections.Owner);
            sec.SetOwner(adminSid);
            key.SetAccessControl(sec);

            var sec2 = key.GetAccessControl(AccessControlSections.Access);
            var rule = new RegistryAccessRule(
                adminSid,
                RegistryRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow);
            sec2.AddAccessRule(rule);
            key.SetAccessControl(sec2);

            Log.Ok($"服务注册项 ACL 已修复: {serviceName}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"修复服务 ACL 失败 {serviceName}: {ex.Message}");
            return false;
        }
    }
}
