using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HardmacroCraft.Services;

/// <summary>
/// 启动器内存优化（v0.1.3，参考 PCL / HMCL 的内存管理思路）：
/// 1) 重大操作（版本安装 / 整合包导入 / 批量下载 / 游戏启动）结束后延迟做一次
///    完整 GC + 物理工作集回收 —— 下载缓冲、临时文件句柄、JSON 解析残留在这一刻集中释放，
///    避免启动器长挂后台时占用持续走高；
/// 2) 空闲时段定时优化（每 5 分钟检查一次，仅在启动器完全空闲时执行，
///    绝不与游戏启动 / 下载任务抢占 CPU）；
/// 3) 设置页可关闭（AppSettings.AutoMemoryOptimize，默认开）。
/// GC 策略配套：csproj 显式工作站并发 GC（ServerGarbageCollector=false），
/// 桌面单窗口应用下工作集与暂停时间都优于服务器 GC。
///
/// v0.1.12 内存占用口径修复：此前设置页把 WorkingSet64（完整工作集，含大量系统 DLL
/// 与共享映射）当作“内存占用”展示，数值与任务管理器对不上。
/// v0.20.6：专用工作集直接取 PSAPI PROCESS_MEMORY_COUNTERS_EX2.PrivateWorkingSetSize
///（系统统计字段），此前的 QueryWorkingSetEx 自算实现存在结构性错误、读数失真。
/// 当前设置页双口径：
///   - 专用工作集（PrivateWorkingSetMb）= EX2.PrivateWorkingSetSize，任务管理器同口径；
///   - 提交大小（PrivateMb）= EX.PrivateUsage。
/// </summary>
public static class MemoryManager
{
    private static readonly object Lock = new();
    private static System.Timers.Timer? _idleTimer;

    /// <summary>当前进程物理工作集（MB）。日志与测试断言用。</summary>
    public static long WorkingSetMb
    {
        get
        {
            using var p = Process.GetCurrentProcess();
            p.Refresh();
            return p.WorkingSet64 / (1024 * 1024);
        }
    }

    /// <summary>
    /// 当前进程专用内存 / 提交大小（MB）—— 与任务管理器「详细信息 → 提交大小」一致。
    /// 非 Windows 或 P/Invoke 失败时回退 PrivateMemorySize64。
    /// </summary>
    public static long PrivateMb
    {
        get
        {
            if (OperatingSystem.IsWindows() && TryGetPrivateUsage(out var usage) && usage > 0)
                return usage / (1024 * 1024);
            using var p = Process.GetCurrentProcess();
            p.Refresh();
            return p.PrivateMemorySize64 / (1024 * 1024);
        }
    }

    /// <summary>
    /// v0.1.13：专用工作集（MB）—— 与任务管理器默认「内存」列完全同口径（只统计
    /// 本进程独占、且驻留在物理内存的页）。
    /// v0.20.6：改为直接读取 PSAPI PROCESS_MEMORY_COUNTERS_EX2.PrivateWorkingSetSize。
    /// 此前用 QueryWorkingSetEx 自行统计：未填写每项 VirtualAddress、按 IntPtr 大小
    /// 而非 WORKING_SET_EX_INFORMATION 结构大小步进读取，数值严重失真（用户反馈
    /// 「内存占用显示不准」的根因）。EX2 字段由系统直接给出，无需自行遍历页表。
    /// </summary>
    public static long PrivateWorkingSetMb
    {
        get
        {
            if (OperatingSystem.IsWindows() && TryGetPrivateWorkingSet(out var bytes) && bytes > 0)
                return bytes / (1024 * 1024);
            // 非 Windows / 系统不提供 EX2 时退回完整工作集（仅作展示兜底）
            return WorkingSetMb;
        }
    }

    /// <summary>读取 PROCESS_MEMORY_COUNTERS_EX2 的专用工作集字节数（仅 Windows）。</summary>
    private static bool TryGetPrivateWorkingSet(out long bytes)
    {
        bytes = 0;
        try
        {
            var counters = new PROCESS_MEMORY_COUNTERS_EX2
            {
                cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX2>(),
            };
            if (!GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.cb))
                return false;
            var value = (long)counters.PrivateWorkingSetSize;
            if (value <= 0) return false;
            bytes = value;
            return true;
        }
        catch { return false; }
    }

    private static bool TryGetPrivateUsage(out long privateUsage)
    {
        privateUsage = 0;
        try
        {
            var counters = new PROCESS_MEMORY_COUNTERS_EX
            {
                cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX>(),
            };
            if (!GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.cb))
                return false;
            privateUsage = counters.PrivateUsage.ToInt64();
            return true;
        }
        catch { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public IntPtr PrivateUsage;
    }

    /// <summary>v0.20.6：PSAPI 扩展版计数器 —— 末尾两项含系统统计的专用工作集。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX2
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public IntPtr PrivateUsage;
        public UIntPtr PrivateWorkingSetSize;
        public UIntPtr SharedCommitUsage;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr hProcess, ref PROCESS_MEMORY_COUNTERS_EX counters, uint cb);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr hProcess, ref PROCESS_MEMORY_COUNTERS_EX2 counters, uint cb);

    /// <summary>
    /// 启动器是否忙碌（游戏启动流程 / 任务中心运行中的任务）。
    /// 忙碌时自动优化直接跳过 —— GC 暂停若打断下载进度回调节奏得不偿失。
    /// </summary>
    public static bool IsLauncherBusy()
    {
        if (LaunchProgressHub.Current.Running) return true;
        foreach (var t in DownloadTaskService.Instance.Snapshot())
            if (t.IsActive) return true;
        return false;
    }

    /// <summary>
    /// 立即执行一次内存优化：两轮完整 GC（2 代 + LOH 压缩）+ 等待终结器 + Windows 下
    /// SetProcessWorkingSetSize(-1,-1) 把物理工作集还给系统（PCL「内存优化」同款；
    /// 托管对象本就由 GC 回收，工作集收缩的是物理内存占用，对象仍按需换回）。
    /// 返回（优化前, 优化后）托管堆字节数，供日志 / 测试断言。
    /// </summary>
    public static (long Before, long After) OptimizeNow()
    {
        var before = GC.GetTotalMemory(false);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (OperatingSystem.IsWindows())
        {
            try { _ = SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1)); }
            catch { /* 最低工作集限制 / 权限不足时忽略 —— GC 收益已经拿到 */ }
        }
        return (before, GC.GetTotalMemory(false));
    }

    /// <summary>
    /// v0.1.12：带工作集口径的完整优化结果 ——
    /// （物理工作集优化前/后 MB，托管堆优化前/后 MB，专用内存优化后 MB）。
    /// 设置页「立即清理」据此展示真实收益：此前只报托管堆（几十 MB 级别），
    /// 与任务管理器里几百 MB 的变化对不上，看起来像“算错了”。
    /// </summary>
    public static (long WsBefore, long WsAfter, long ManagedBefore, long ManagedAfter, long PrivateAfter)
        OptimizeNowDetailed()
    {
        // v0.15.2：口径统一 —— 此前清理收益用「完整工作集」（WorkingSet64），而设置页
        // 默认文案用「专用工作集」（任务管理器同口径），同一个页面两个口径互相打架，
        // 用户看到清理收益数字与默认文案对不上（「默认文案计算不正确」根因）。
        // 现在统一为专用工作集口径（非 Windows 时 QueryWorkingSetEx 不可用 → 兜底完整工作集）。
        var wsBefore = PrivateWorkingSetMb;
        var (mBefore, mAfter) = OptimizeNow();
        return (wsBefore, PrivateWorkingSetMb, mBefore / (1024 * 1024), mAfter / (1024 * 1024), PrivateMb);
    }

    /// <summary>
    /// 重大操作结束后调用：延迟 1.5 秒在后台线程做优化（给 UI 收尾渲染留时间），
    /// 不阻塞调用方。AutoMemoryOptimize 关闭时不动作。
    /// </summary>
    public static void OptimizeAfterHeavyOp()
    {
        if (!AppSettings.Instance.AutoMemoryOptimize) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500);
                OptimizeNow();
            }
            catch { /* 后台优化失败绝不影响业务 */ }
        });
    }

    /// <summary>
    /// 启动空闲定时优化（App.OnStartup 调用一次，重复调用幂等）。
    /// 每次触发先判断忙碌与设置开关，两个条件都不满足才真正 GC。
    /// </summary>
    public static void Initialize()
    {
        lock (Lock)
        {
            if (_idleTimer != null) return;
            _idleTimer = CreateTimer();
        }
    }

    /// <summary>v0.16.2：按设置页选择的周期（分钟）重建空闲定时器；0 = 停止定时触发。</summary>
    public static void ApplyInterval(int minutes)
    {
        lock (Lock)
        {
            _idleTimer?.Dispose();
            _idleTimer = minutes > 0 ? CreateTimer(minutes) : null;
        }
    }

    private static System.Timers.Timer CreateTimer(int minutes = 5)
    {
        var timer = new System.Timers.Timer(TimeSpan.FromMinutes(minutes).TotalMilliseconds)
        {
            AutoReset = true,
        };
        timer.Elapsed += (_, _) => AutoOptimize();
        timer.Start();
        return timer;
    }

    private static void AutoOptimize()
    {
        try
        {
            if (!AppSettings.Instance.AutoMemoryOptimize) return;
            if (AppSettings.Instance.AutoCleanIntervalMinutes <= 0) return;
            if (IsLauncherBusy()) return;
            OptimizeNow();
        }
        catch { /* 定时优化失败静默 */ }
    }

    // ---- Windows 物理工作集回收 ----

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
}
