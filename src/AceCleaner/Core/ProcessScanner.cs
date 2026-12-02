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
        var raw = QueryProtectionByte(proc.Pid);
        if (raw is null) return;

        proc.ProtectionByte = raw.Value;

        var type = raw.Value & 0x07;
        var level = (raw.Value >> 4) & 0x0F;

        proc.Protected = level > 0;
        proc.ProtectionText = level switch
        {
            0 => "None",
            1 => $"PPL-Light (type={type})",
            2 => $"PPL-Full  (type={type})",
            _ => $"Unknown(0x{raw.Value:X2})",
        };
    }

    /// <summary>读取单个进程的 PS_PROTECTION 原始字节；打不开或查询失败返回 null。</summary>
    private static byte? QueryProtectionByte(int pid)
    {
        if (pid <= 0) return null;

        // ProcessProtectionInformation 官方要求 PROCESS_QUERY_INFORMATION；
        // 先试更宽松的 LIMITED（普通进程足够），失败再退到 QUERY_INFORMATION。
        // PPL 进程（lsass / csrss）的 DACL 只放行 Administrators，必须管理员 + SeDebug 才能打开。
        ReadOnlySpan<uint> accesses = stackalloc uint[]
        {
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION,
            NativeMethods.PROCESS_QUERY_INFORMATION,
        };

        var buf = Marshal.AllocHGlobal(4);
        try
        {
            foreach (var access in accesses)
            {
                var handle = NativeMethods.OpenProcess(access, false, pid);
                if (handle == IntPtr.Zero) continue;

                try
                {
                    Marshal.WriteInt32(buf, 0);
                    var status = NativeMethods.NtQueryInformationProcess(
                        handle, NativeMethods.ProcessProtectionInformation, buf, 4, out _);

                    if (!NativeMethods.NtFailed(status))
                        return Marshal.ReadByte(buf);
                }
                finally
                {
                    NativeMethods.CloseHandle(handle);
                }
            }

            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    /// <summary>
    /// 枚举**全系统**进程的 PS_PROTECTION，作为 EPROCESS 字段定位的正负样本。
    /// 正样本按保护级别分组取样（级别种类越多，Protection 偏移越容易唯一确定），
    /// 负样本取普通进程，用来约束「同一位置在未受保护进程上必须为 0」。
    /// 注意：不要只取 ACE 进程 —— lsass / csrss / services 这些系统 PPL 进程才是稳定锚点。
    /// </summary>
    public static List<ProtectionSample> ScanProtectionSamples(int maxPerKind = 6)
    {
        var all = new List<ProtectionSample>();

        var snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snapshot == (IntPtr)(-1)) return all;

        try
        {
            var entry = new NativeMethods.PROCESSENTRY32W
            {
                dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>(),
            };

            if (!NativeMethods.Process32First(snapshot, ref entry)) return all;

            do
            {
                var pid = (int)entry.th32ProcessID;
                if (pid <= 0) continue;

                var prot = QueryProtectionByte(pid);
                if (prot is null) continue;

                all.Add(new ProtectionSample((uint)pid, prot.Value));

            } while (NativeMethods.Process32Next(snapshot, ref entry));
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }

        var positives = all
            .Where(s => s.Protection > 0)
            .GroupBy(s => s.Protection)
            .SelectMany(g => g.Take(2))
            .Take(maxPerKind)
            .ToList();

        var negatives = all
            .Where(s => s.Protection == 0)
            .Take(maxPerKind)
            .ToList();

        return positives.Concat(negatives).ToList();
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
