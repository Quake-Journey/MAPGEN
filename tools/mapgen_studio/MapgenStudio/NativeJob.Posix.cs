#if !WINDOWS
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace MapgenStudio;

/// <summary>
/// The POSIX face of the job (the Linux port of the Windows job object in NativeJob.cs): the run's process group IS
/// the job - pause stops the group, stop ends the group, and closing the Studio ends the group (kill-on-close). A
/// machine that will not let the parent reshape a started process's group finds the members through the process
/// tree from the run instead - never the group it was started in, which would be the Studio's own.
/// </summary>
public sealed class NativeJob : IDisposable
{
    public int ProcessId { get; private set; }
    private int _pgid;
    private int _cpus;
    private string _priority = "below";
    private Process? _head;

    public NativeJob() { }

    /// <summary>
    /// Limits for every process in the job: <paramref name="cpus"/> logical CPUs - performance cores only - and the
    /// priority. Asked before <see cref="Start"/>, and applied to every member as it is found.
    /// </summary>
    public void Limit(int cpus, string priority)
    {
        _cpus = Math.Clamp(cpus, 1, Environment.ProcessorCount);
        _priority = priority;
        if (_pgid != 0)
            ApplyLimits();
    }

    private void ApplyLimits()
    {
        var mask = MaskFor(_cpus);
        var nice = _priority switch { "idle" => 19, "normal" => 0, _ => 10 };
        foreach (var id in Processes())
            try
            {
                NativeSetAffinity(id, mask);
                NativeSetPriority(id, nice);
            }
            catch (Exception) { }
    }

    private static ulong MaskFor(int cpus)
    {
        var fast = PerformanceCpus();
        if (fast.Count == 0)
            return cpus >= 64 ? ulong.MaxValue : (1UL << cpus) - 1UL;
        var take = Math.Max(1, (int)Math.Floor((double)cpus * fast.Count / Math.Max(1, Environment.ProcessorCount)));
        var bad = FaultyCpus(fast);
        var usable = fast.Where(i => !bad.Contains(i)).ToList();
        if (usable.Count == 0)
            usable = fast;
        ulong mask = 0;
        foreach (var i in usable.Take(take))
            if (i < 64)
                mask |= 1UL << i;
        return mask;
    }

    /// <summary>The CPU mask the run takes, as the job object's would be.</summary>
    public static ulong Mask(int cpus) => MaskFor(cpus);

    public static void WarmFaultyCpus() { }
    public static HashSet<int> FaultyCpus(List<int> fast) => new();

    /// <summary>The logical CPUs of the highest efficiency class, ascending; empty when it cannot be read.</summary>
    public static List<int> PerformanceCpus()
    {
        var list = new List<(int index, int capacity)>();
        for (var i = 0; i < Environment.ProcessorCount; i++)
        {
            var path = $"/sys/devices/system/cpu/cpu{i}/cpu_capacity";
            try
            {
                if (File.Exists(path) && long.TryParse(File.ReadAllText(path).Trim(), out var cap) && cap > 0)
                    list.Add((i, (int)Math.Min(cap, int.MaxValue)));
            }
            catch (Exception) { }
        }
        if (list.Count == 0)
            return new List<int>();
        var top = list.Max(x => x.capacity);
        // a real class split: anything under half the biggest core's capacity is not one class
        return list.Where(x => x.capacity * 2 > top).Select(x => x.index).OrderBy(x => x).ToList();
    }

    /// <summary>Start <paramref name="exe"/> with <paramref name="args"/> at the head of the job's process group.</summary>
    public void Start(string exe, IEnumerable<string> args, string workDir)
    {
        var si = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args)
            si.ArgumentList.Add(a);
        _head = Process.Start(si) ?? throw new InvalidOperationException("Could not start " + exe);
        ProcessId = _head.Id;
        // the group is the job: every child it spawns is in it. When the machine will not reshape a started
        // process's group, the members are found through the process tree instead.
        _pgid = NativeSetPgid(ProcessId, ProcessId) == 0 ? ProcessId : 0;
        if (_cpus > 0 || _priority != "below")
            ApplyLimits();
    }

    public StreamReader? StandardOutput => _head?.StandardOutput;
    public StreamReader? StandardError => _head?.StandardError;

    /// <summary>The main process has ended; its exit code.</summary>
    public bool Exited(out uint code)
    {
        code = 0;
        try
        {
            if (_head == null)
                return true;
            if (!_head.HasExited)
                return false;
            code = (uint)_head.ExitCode;
            return true;
        }
        catch (Exception) { }
        return false;
    }

    /// <summary>Every process in the job now: the group's members, or the head's family when the group is not ours.</summary>
    public List<int> Processes()
    {
        var ids = new List<int>();
        if (_pgid != 0)
        {
            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(dir), out var pid))
                    continue;
                try
                {
                    foreach (var line in File.ReadLines(Path.Combine(dir, "status")))
                        if (line.StartsWith("PGid:", StringComparison.Ordinal) &&
                            int.TryParse(line["PGid:".Length..].Trim(), out var g) && g == _pgid)
                        {
                            ids.Add(pid);
                            break;
                        }
                }
                catch (Exception) { }        // gone while read
            }
            return ids;
        }
        // no group of our own: every process descended from the head, read from /proc's PPid
        var parent = new Dictionary<int, int>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out var pid))
                continue;
            try
            {
                foreach (var line in File.ReadLines(Path.Combine(dir, "status")))
                    if (line.StartsWith("PPid:", StringComparison.Ordinal))
                    {
                        parent[pid] = int.TryParse(line["PPid:".Length..].Trim(), out var p) ? p : 0;
                        break;
                    }
            }
            catch (Exception) { }
        }
        if (!parent.ContainsKey(ProcessId))
            return ids;
        var frontier = new Queue<int>(new[] { ProcessId });
        while (frontier.Count > 0)
        {
            var id = frontier.Dequeue();
            ids.Add(id);
            foreach (var (child, ppid) in parent)
                if (ppid == id)
                    frontier.Enqueue(child);
        }
        return ids;
    }

    /// <summary>Suspend (pause) or resume every process in the job.</summary>
    public void Suspend(bool suspend)
    {
        var sig = suspend ? SIGSTOP : SIGCONT;
        foreach (var id in Processes())
            try { NativeKill(id, sig); } catch (Exception) { }
    }

    /// <summary>CPU time of every process in the job, in 100 ns units - what a pause must hold still.</summary>
    public long CpuTime()
    {
        var total = 0.0;
        foreach (var id in Processes())
            total += TicksOf(id);
        // /proc's stat is in clock ticks; 100 is the HZ every distro that matters here keeps, and this is display
        // and pause bookkeeping only
        return (long)(total * 1e7);
    }

    private static double TicksOf(int pid)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var open = stat.LastIndexOf(')');
            var fields = stat[(open + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // after the comm: utime is field 12 and stime 13 of the whole line
            return double.Parse(fields[11], CultureInfo.InvariantCulture)
                 + double.Parse(fields[12], CultureInfo.InvariantCulture);
        }
        catch (Exception) { }
        return 0;
    }

    /// <summary>Row 410: the memory the job's processes hold now (their working sets), in bytes.</summary>
    public long MemoryBytes()
    {
        long sum = 0;
        foreach (var id in Processes())
        {
            try
            {
                foreach (var line in File.ReadLines($"/proc/{id}/status"))
                    if (line.StartsWith("VmRSS:", StringComparison.Ordinal))
                    {
                        var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        sum += long.Parse(f[1], CultureInfo.InvariantCulture) * 1024;
                        break;
                    }
            }
            catch (Exception) { }
        }
        return sum;
    }

    /// <summary>
    /// Every process of the job ended - and waited for (5 s at most): a terminated process keeps its files open
    /// until it has really gone, and the window reads them right after.
    /// </summary>
    public void Stop()
    {
        foreach (var id in Processes())
            try { NativeKill(id, SIGTERM); } catch (Exception) { }
        var until = DateTime.Now.AddSeconds(5);
        while (Processes().Count > 0 && DateTime.Now < until)
            Thread.Sleep(50);
    }

    public void Dispose()
    {
        // kill-on-close: whatever still runs in the job ends here
        foreach (var id in Processes())
            try { NativeKill(id, SIGKILL); } catch (Exception) { }
        _head = null;
    }

    // ---- libc -----------------------------------------------------------------------------------------------

    private const int SIGTERM = 15, SIGKILL = 9, SIGSTOP = 19, SIGCONT = 18;

    [DllImport("libc", SetLastError = true)]
    private static extern int setpgid(int pid, int pgid);
    [DllImport("libc", SetLastError = true)]
    private static extern int kill(int pid, int sig);
    [DllImport("libc", SetLastError = true)]
    private static extern int setpriority(int which, int who, int prio);
    [DllImport("libc", SetLastError = true)]
    private static extern int sched_setaffinity(int pid, nuint cpusetsize, ref ulong mask);

    private static int NativeSetPgid(int pid, int pgid) => setpgid(pid, pgid);
    private static void NativeKill(int pid, int sig)
    {
        if (kill(pid, sig) != 0)
            throw new InvalidOperationException("kill failed");
    }
    private static int NativeSetPriority(int pid, int nice) => setpriority(0, pid, nice);
    private static int NativeSetAffinity(int pid, ulong mask) => sched_setaffinity(pid, 8, ref mask);
}
#endif