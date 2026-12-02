using System.Diagnostics;
using System.Runtime.InteropServices;
using AceCleaner.Native;

namespace AceCleaner.Core;

public enum KillOutcome
{
    Terminated,
    AlreadyExited,
    AccessDenied,
    ProtectedNeedsKernel,
    SuspendedOnly,
    Failed,
}

public sealed class KillReport
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public KillOutcome Outcome { get; set; }
    public string Detail { get; set; } = "";
    public bool Success => Outcome is KillOutcome.Terminated or KillOutcome.AlreadyExited;
}

public static class ProcessKiller
{
    /// <summary>
    /// 分层终止：普通 → 全权限 → NtTerminateProcess → 线程挂起兜底。
    /// 返回 ProtectedNeedsKernel 时说明该进程带 PPL，必须走内核路径。
    /// </summary>
    public static KillReport Kill(AceProcess proc)
    {
        var report = new KillReport { Pid = proc.Pid, Name = proc.Name };

        if (!IsAlive(proc.Pid))
        {
            report.Outcome = KillOutcome.AlreadyExited;
            report.Detail = "进程已不存在";
            return report;
        }

        // Tier 1: 常规权限
        if (TryTerminate(proc.Pid,
                NativeMethods.PROCESS_TERMINATE |
                NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION |
                NativeMethods.SYNCHRONIZE, out var err1))
        {
            report.Outcome = KillOutcome.Terminated;
            report.Detail = "TerminateProcess 成功";
            Log.Ok($"已终止 {proc.Name} (PID {proc.Pid})");
            return report;
        }

        // Tier 2: 全权限（部分 ACE 版本只检查 specific rights 组合）
        if (TryTerminate(proc.Pid, NativeMethods.PROCESS_ALL_ACCESS, out var err2))
        {
            report.Outcome = KillOutcome.Terminated;
            report.Detail = "TerminateProcess(ALL_ACCESS) 成功";
            Log.Ok($"已终止 {proc.Name} (PID {proc.Pid}) [ALL_ACCESS]");
            return report;
        }

        // Tier 3: 直接调 NtTerminateProcess（绕过一部分用户态 hook）
        if (TryNtTerminate(proc.Pid, out var err3))
        {
            report.Outcome = KillOutcome.Terminated;
            report.Detail = "NtTerminateProcess 成功";
            Log.Ok($"已终止 {proc.Name} (PID {proc.Pid}) [Nt]");
            return report;
        }

        // Tier 4: 诊断失败原因
        var status = Diagnose(proc, out var diagDetail);

        if (status == KillOutcome.ProtectedNeedsKernel)
        {
            report.Outcome = KillOutcome.ProtectedNeedsKernel;
            report.Detail = diagDetail;
            Log.Warn($"{proc.Name} (PID {proc.Pid}) 受 {proc.ProtectionText} 保护，需内核层处理");
            return report;
        }

        // Tier 5: 挂起全部线程（至少让 ACE 停止工作，无法真正退出进程）
        var suspended = SuspendAllThreads(proc.Pid);
        if (suspended > 0)
        {
            report.Outcome = KillOutcome.SuspendedOnly;
            report.Detail = $"终止被拒绝(err={err1}/{err2}/{err3})，已挂起 {suspended} 个线程";
            Log.Warn($"{proc.Name} (PID {proc.Pid}) 无法终止，已挂起 {suspended} 线程");
            return report;
        }

        report.Outcome = KillOutcome.Failed;
        report.Detail = $"全部手段失败 err={err1}/{err2}/{err3} | {diagDetail}";
        Log.Error($"{proc.Name} (PID {proc.Pid}) 终止失败: {report.Detail}");
        return report;
    }

    /// <summary>
    /// 多轮终止：应对"服务立刻拉起"的守护行为。
    /// 每轮重新扫描进程列表 —— 守护会用**新 PID** 拉起进程，只重试旧 PID 永远杀不干净。
    /// 返回结果按 PID 去重，保留每个进程的最终状态，避免汇总时分子大于分母。
    /// </summary>
    public static List<KillReport> KillLoop(IEnumerable<AceProcess> processes, int rounds = 5, int delayMs = 400)
    {
        var latestByPid = new Dictionary<int, KillReport>();
        var pending = processes.ToList();

        for (var round = 1; round <= rounds && pending.Count > 0; round++)
        {
            if (round > 1)
            {
                Thread.Sleep(delayMs);

                // 守护可能已用新 PID 拉起进程，把新出现的 ACE 进程并入待杀列表
                foreach (var p in ProcessScanner.Scan())
                {
                    if (pending.All(x => x.Pid != p.Pid) &&
                        latestByPid.All(x => x.Key != p.Pid))
                    {
                        Log.Warn($"发现守护拉起的新进程: {p.Name} (PID {p.Pid})");
                        pending.Add(p);
                    }
                }
            }

            var next = new List<AceProcess>();
            foreach (var p in pending)
            {
                var r = Kill(p);
                latestByPid[p.Pid] = r;   // 覆盖旧记录，只留最终状态

                if (!r.Success && r.Outcome != KillOutcome.AlreadyExited)
                    next.Add(p);
            }

            pending = next;
            if (pending.Count > 0)
                Log.Info($"第 {round} 轮后仍有 {pending.Count} 个 ACE 进程存活（疑似守护拉起），继续重试");
        }

        return latestByPid.Values.OrderBy(r => r.Pid).ToList();
    }

    // ────────────────────────────────────────────────────────────

    private static bool TryTerminate(int pid, uint access, out int lastError)
    {
        lastError = 0;
        var handle = NativeMethods.OpenProcess(access, false, pid);
        if (handle == IntPtr.Zero)
        {
            lastError = Marshal.GetLastWin32Error();
            return false;
        }

        try
        {
            if (NativeMethods.TerminateProcess(handle, 0xDEAD))
            {
                WaitExit(handle, 3000);
                return true;
            }
            lastError = Marshal.GetLastWin32Error();
            return false;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static bool TryNtTerminate(int pid, out int status)
    {
        status = 0;
        var handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_TERMINATE | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
        {
            status = Marshal.GetLastWin32Error();
            return false;
        }

        try
        {
            status = NativeMethods.NtTerminateProcess(handle, 0xDEAD);
            if (!NativeMethods.NtFailed(status))
            {
                WaitExit(handle, 3000);
                return true;
            }
            return false;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static KillOutcome Diagnose(AceProcess proc, out string detail)
    {
        detail = "";
        var handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, proc.Pid);

        if (handle == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            detail = $"OpenProcess(QUERY_LIMITED) 失败 err={err}";
            return err == 5 ? KillOutcome.AccessDenied : KillOutcome.Failed;
        }

        try
        {
            var buf = Marshal.AllocHGlobal(4);
            try
            {
                Marshal.WriteInt32(buf, 0);
                var st = NativeMethods.NtQueryInformationProcess(
                    handle, NativeMethods.ProcessProtectionInformation, buf, 4, out _);
                if (NativeMethods.NtFailed(st))
                {
                    detail = $"NtQueryInformationProcess 失败 status=0x{st:X8}";
                    return KillOutcome.Failed;
                }

                var raw = Marshal.ReadByte(buf);
                var level = (raw >> 4) & 0x0F;
                var type = raw & 0x07;

                if (level > 0)
                {
                    detail = $"PS_PROTECTION=0x{raw:X2} level={level} type={type}";
                    return KillOutcome.ProtectedNeedsKernel;
                }

                detail = $"非 PPL(0x{raw:X2})，但打开终止句柄被拒 —— 疑似 ObRegisterCallbacks 保护";
                return KillOutcome.AccessDenied;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static int SuspendAllThreads(int pid)
    {
        var count = 0;
        foreach (var tid in ProcessScanner.GetThreadIds(pid))
        {
            var h = NativeMethods.OpenThread(NativeMethods.THREAD_SUSPEND_RESUME, false, tid);
            if (h == IntPtr.Zero) continue;
            try
            {
                if (NativeMethods.SuspendThread(h) != 0xFFFFFFFF) count++;
            }
            finally
            {
                NativeMethods.CloseHandle(h);
            }
        }
        return count;
    }

    private static void WaitExit(IntPtr handle, int timeoutMs)
    {
        if (handle == IntPtr.Zero) return;
        NativeMethods.WaitForSingleObject(handle, (uint)timeoutMs);
    }

    public static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }
}
