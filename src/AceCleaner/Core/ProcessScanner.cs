using System.Runtime.InteropServices;
using System.Text;
using AceCleaner.Native;

namespace AceCleaner.Core;

public sealed class AceProcess
{
    public int Pid { get; init; }
    public uint ParentPid { get; init; }
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public bool Protected { get; set; }
    public byte ProtectionByte { get; set; }
    public string ProtectionText { get; set; } = "None";

    public override string ToString() => $"{Name} (PID {Pid})";
}

public static class ProcessScanner
{
    public static List<AceProcess> Scan()
    {
        var list = new List<AceProcess>();
        var snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snapshot == (IntPtr)(-1)) return list;

        try
        {
            var entry = new NativeMethods.PROCESSENTRY32W
            {
                dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>(),
            };

            if (!NativeMethods.Process32First(snapshot, ref entry)) return list;

            do
            {
                var exeName = entry.szExeFile ?? "";
                if (string.IsNullOrEmpty(exeName)) continue;

                var path = TryGetImagePath((int)entry.th32ProcessID);

                var nameHit = AceCatalog.IsProcessName(exeName);
                var pathHit = AceCatalog.PathLooksLikeAce(path);

                if (!nameHit && !pathHit) continue;

                var proc = new AceProcess
                {
                    Pid = (int)entry.th32ProcessID,
                    ParentPid = entry.th32ParentProcessID,
                    Name = exeName,
                    Path = path,
                };

                FillProtection(proc);
                list.Add(proc);

            } while (NativeMethods.Process32Next(snapshot, ref entry));
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }

        return list.OrderBy(p => p.Pid).ToList();
    }

    public static string TryGetImagePath(int pid)
    {
        var handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return "";

        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size))
                return sb.ToString(0, (int)size);
            return "";
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>
    /// 读取 PS_PROTECTION（PROCESSINFOCLASS = 61）。
    /// 单字节位域：Type:3 | Audit:1 | Level:4
    /// Level: 0=None 1=Light 2=Full
    /// </summary>
    private static void FillProtection(AceProcess proc)
    {
        var handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, proc.Pid);
        if (handle == IntPtr.Zero) return;

        var buf = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(buf, 0);
            var status = NativeMethods.NtQueryInformationProcess(
                handle, NativeMethods.ProcessProtectionInformation, buf, 4, out _);

            if (NativeMethods.NtFailed(status)) return;

            var raw = Marshal.ReadByte(buf);
            proc.ProtectionByte = raw;

            var type = raw & 0x07;
            var level = (raw >> 4) & 0x0F;

            proc.Protected = level > 0;
            proc.ProtectionText = level switch
            {
                0 => "None",
                1 => $"PPL-Light (type={type})",
                2 => $"PPL-Full  (type={type})",
                _ => $"Unknown(0x{raw:X2})",
            };
        }
        catch
        {
            // 忽略
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>枚举指定进程的所有线程 ID（用于挂起兜底策略）。</summary>
    public static List<uint> GetThreadIds(int pid)
    {
        var result = new List<uint>();
        var snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPTHREAD, 0);
        if (snapshot == (IntPtr)(-1)) return result;

        try
        {
            var entry = new NativeMethods.THREADENTRY32
            {
                dwSize = (uint)Marshal.SizeOf<NativeMethods.THREADENTRY32>(),
            };
            if (!NativeMethods.Thread32First(snapshot, ref entry)) return result;

            do
            {
                if (entry.th32OwnerProcessID == (uint)pid)
                    result.Add(entry.th32ThreadID);
            } while (NativeMethods.Thread32Next(snapshot, ref entry));
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }

        return result;
    }
}
