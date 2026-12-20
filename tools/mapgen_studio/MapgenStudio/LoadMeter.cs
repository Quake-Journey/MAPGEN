using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace MapgenStudio;

/// <summary>
/// The machine's load beside the run (ledger row 410; the PO, 05.10, after YuE2 Studio's card: «индикаторы загрузки
/// CPU/RAM»): the processor and the memory of the whole computer, and what the generation itself takes of each - its
/// job's processes. A card of rows, a label, a value and a bar each; sampled on the window's beat.
/// </summary>
public sealed class LoadMeter : Border
{
    private readonly (TextBlock value, ProgressBar bar) _cpu, _ram, _gpu, _vram, _genCpu, _genRam;
    private ulong _idle, _kernel, _user;
    private double _lBusy, _lIdle;
    private bool _lSampled;
    private double _memTotal, _memUsed;
    private long _jobCpu = -1;
    private DateTime _jobAt;
    private Generation? _jobOf;

    public LoadMeter(bool overlay = false)
    {
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(16, 12, 16, 12);
        Background = new SolidColorBrush(Color.FromArgb(overlay ? (byte)150 : (byte)255, 0x20, 0x22, 0x27));
        BorderBrush = new SolidColorBrush(Color.FromArgb(60, 0xff, 0xff, 0xff));
        BorderThickness = new Thickness(1);
        Width = 280;
        var rows = new StackPanel { Spacing = 2 };
        rows.Children.Add(new TextBlock { Text = Loc.T("load.title"), FontWeight = FontWeight.SemiBold, FontSize = 14,
                                          Margin = new Thickness(0, 0, 0, 6) });
        _cpu = Row(rows, Loc.T("load.cpu"));
        _ram = Row(rows, Loc.T("load.ram"));
        // the PO 05.10: the graphics card too, its load and its memory (GpuStats: Windows' own counters, any maker)
        _gpu = Row(rows, Loc.T("load.gpu"));
        _vram = Row(rows, Loc.T("load.vram"));
        GpuStats.Start();
        // brief 24 D2: what the generator's share is of, and why its edits use one CPU
        _genCpu = Row(rows, Loc.T("load.gen.cpu"), Loc.T("load.gen.cpu.tip"));
        _genRam = Row(rows, Loc.T("load.gen.ram"));
        Child = rows;
        SampleMachine();      // the first sample is the base of the next
    }

    private static (TextBlock, ProgressBar) Row(StackPanel rows, string label, string? tip = null)
    {
        var name = new TextBlock { Text = label, FontSize = 13, Opacity = 0.8 };
        var value = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 2) };
        head.Children.Add(name);
        Grid.SetColumn(value, 1);
        head.Children.Add(value);
        var bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, MinHeight = 6, CornerRadius = new CornerRadius(3),
                                    Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xc5, 0x5e)) };
        if (tip != null)
        {
            ToolTip.SetTip(head, tip);
            ToolTip.SetTip(bar, tip);
        }
        rows.Children.Add(head);
        rows.Children.Add(bar);
        return (value, bar);
    }

    /// <summary>The generator's last share of the whole machine, percent (brief 24 D2: the load box's header); null when none runs.</summary>
    public double? GeneratorShare { get; private set; }

    /// <summary>One beat: the machine since the last one, the run's job since its last one.</summary>
    public void Update(Generation? g)
    {
        var cpu = SampleMachine();
        if (cpu >= 0)
            Set(_cpu, cpu, $"{cpu:0}%");
        double total = 0;
        if (Mem())
        {
            total = _memTotal;
            var used = _memUsed;
            Set(_ram, 100.0 * used / total, $"{Gb(used)} / {Gb(total)} GB");
        }
        if (GpuStats.Percent >= 0)
            Set(_gpu, GpuStats.Percent, $"{GpuStats.Percent:0}%");
        else
            Set(_gpu, 0, "—");
        if (GpuStats.VramTotal > 0)
            Set(_vram, 100.0 * GpuStats.VramUsed / GpuStats.VramTotal, $"{Gb(GpuStats.VramUsed)} / {Gb(GpuStats.VramTotal)} GB");
        else
            Set(_vram, 0, GpuStats.VramUsed > 0 ? $"{Gb(GpuStats.VramUsed)} GB" : "—");
        if (g is not { Running: true })
        {
            Set(_genCpu, 0, "—");
            Set(_genRam, 0, "—");
            _jobCpu = -1;
            GeneratorShare = null;
            return;
        }
        // the job's CPU time against the wall clock and every logical CPU: its share of the whole machine
        var now = DateTime.Now;
        var t = g.CpuTime();
        if (!ReferenceEquals(g, _jobOf) || t < _jobCpu)
            _jobCpu = -1;
        if (_jobCpu >= 0 && t >= 0)
        {
            var wall = (now - _jobAt).TotalSeconds;
            if (wall > 0.05)
            {
                var share = (t - _jobCpu) / 1e7 / wall / Environment.ProcessorCount * 100;
                Set(_genCpu, share, $"{share:0}%");
                GeneratorShare = share;
            }
        }
        _jobOf = g;
        _jobCpu = t;
        _jobAt = now;
        var bytes = g.MemoryBytes();
        Set(_genRam, total > 0 ? 100.0 * bytes / total : 0, $"{Gb((double)bytes)} GB");
    }

    private static string Gb(double bytes) => (bytes / 1073741824.0).ToString("0.0");

    private static void Set((TextBlock value, ProgressBar bar) row, double percent, string text)
    {
        row.value.Text = text;
        row.bar.Value = Math.Clamp(percent, 0, 100);
        row.bar.Foreground = new SolidColorBrush(percent > 85 ? Color.FromRgb(0xef, 0x44, 0x44)
                                               : percent > 60 ? Color.FromRgb(0xf5, 0x9e, 0x0b)
                                               : Color.FromRgb(0x22, 0xc5, 0x5e));
    }

    /// <summary>The whole machine's busy share since the last call, in percent; -1 the first time.</summary>
    private double SampleMachine()
    {
        if (!OperatingSystem.IsWindows())
            return SampleProcStat();
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
            return -1;
        var (i, k, u) = (idle.Value, kernel.Value, user.Value);
        double result = -1;
        if (_kernel != 0)
        {
            var di = i - _idle;
            var total = (k - _kernel) + (u - _user);       // kernel time includes idle
            if (total > 0)
                result = 100.0 * (total - di) / total;
        }
        (_idle, _kernel, _user) = (i, k, u);
        return result;
    }

    /// <summary>The machine's busy share from /proc/stat's aggregate line; -1 the first time.</summary>
    private double SampleProcStat()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/stat"))
            {
                if (!line.StartsWith("cpu ", StringComparison.Ordinal))
                    continue;
                var f = line[4..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var idle = (double)ulong.Parse(f[3]) + (f.Length > 4 ? ulong.Parse(f[4]) : 0);
                var busy = f.Skip(1).Take(3).Sum(x => (double)ulong.Parse(x))
                           + f.Skip(6).Take(4).Sum(x => (double)ulong.Parse(x));
                double result = -1;
                if (_lSampled)
                {
                    var dIdle = idle - _lIdle;
                    var all = busy + idle - _lBusy - _lIdle;
                    if (all > 0)
                        result = 100.0 * (all - dIdle) / all;
                }
                (_lBusy, _lIdle) = (busy, idle);
                _lSampled = true;
                return result;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
        return -1;
    }

    /// <summary>The machine's memory now, total and used in bytes; false when the platform will not say.</summary>
    private bool Mem()
    {
        _memTotal = _memUsed = 0;
        if (OperatingSystem.IsWindows())
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref mem))
                return false;
            _memTotal = mem.ullTotalPhys;
            _memUsed = mem.ullTotalPhys - mem.ullAvailPhys;
            return true;
        }
        try
        {
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                var parts = line.Split(' ', ':', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                    continue;
                var kB = 1024.0 * double.Parse(parts[1], CultureInfo.InvariantCulture);
                if (parts[0] == "MemTotal")
                    _memTotal = kB;
                else if (parts[0] == "MemAvailable")
                    _memUsed = _memTotal - kB;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
        return _memTotal > 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME64
    {
        public uint Low, High;
        public ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual,
                     ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME64 idle, out FILETIME64 kernel, out FILETIME64 user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
