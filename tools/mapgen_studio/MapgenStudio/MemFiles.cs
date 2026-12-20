using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace MapgenStudio;

/// <summary>
/// Row 411 (Fable's brief 8): the generator's working files in memory - named sections the engine makes
/// (<c>Local\q2mem_&lt;root&gt;/try_0003/q2mg.bsp</c>: a 32-byte header «Q2MEM1», room, size, present, then the
/// bytes). The Studio only reads them, for the plan of the map being built, and asks Windows how much memory is free
/// for the engine's share.
/// </summary>
public static class MemFiles
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>The physical memory free right now, in bytes (0 when the platform will not say).</summary>
    public static ulong FreeBytes()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Linux /proc/meminfo: MemAvailable is what a new mapping can use, in kB
            try
            {
                foreach (var line in File.ReadLines("/proc/meminfo"))
                    if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                        return ulong.Parse(line[14..].Trim().Split(' ')[0]) * 1024;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
            return 0;
        }
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref s) ? s.AvailPhys : 0;
    }

    /// <summary>The engine's ceiling for a run: <paramref name="percent"/> of what is free, in MB; 0 - files.</summary>
    public static ulong AllowedMb(int percent) => percent <= 0 ? 0 : FreeBytes() / 100 * (ulong)percent >> 20;

    /// <summary>A section's bytes while the engine holds it and something is in it; null otherwise.</summary>
    public static byte[]? Read(string root, string relative)
    {
        if (root.Length == 0)
            return null;
        if (!OperatingSystem.IsWindows())
            return ReadPosix(root, relative);
        try
        {
            var name = $@"Local\q2mem_{root}/{relative.Replace('\\', '/')}";
            using var map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            var magic = new byte[8];
            view.ReadArray(0, magic, 0, 8);
            if (System.Text.Encoding.ASCII.GetString(magic, 0, 6) != "Q2MEM1")
                return null;
            var room = view.ReadUInt64(8);
            var size = view.ReadUInt64(16);
            var present = view.ReadUInt64(24);
            if (present == 0 || size == 0 || size > room || size > int.MaxValue)
                return null;
            var bytes = new byte[size];
            view.ReadArray(32, bytes, 0, (int)size);
            // written while read? the size and the flag again: a section being rewritten is skipped this time
            return view.ReadUInt64(24) == 1 && view.ReadUInt64(16) == size ? bytes : null;
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException
                                      or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The POSIX engine keeps its sections where its own rule says: "/q2mem_" + the root and the relative of the
    /// section, every letter or mark that is not alphanumeric made an underscore - the same name the reader builds
    /// by the same rule (the fixture's <c>put_section</c>), and a name whose section is held while any process
    /// holds its mapping: the run's own holders keep the bytes while the run reads them
    /// </summary>
    private static byte[]? ReadPosix(string root, string relative)
    {
        try
        {
            var plain = root + "/" + relative.Replace('\\', '/');
            var name = "/q2mem_";
            foreach (var c in plain)
                name += (char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            if (name.Length > 270)
                return null;
            using var fs = File.OpenRead($"/dev/shm{name}");
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            var all = ms.ToArray();
            if (all.Length < 32 || System.Text.Encoding.ASCII.GetString(all, 0, 6) != "Q2MEM1")
                return null;
            var room = ReadUInt64(all, 8);
            var size = ReadUInt64(all, 16);
            var present = ReadUInt64(all, 24);
            if (present == 0 || size == 0 || size > room || size > int.MaxValue || all.Length < 32 + (long)size)
                return null;
            var bytes = new byte[size];
            Array.Copy(all, 32, bytes, 0, (int)size);
            // written while read? the size and the flag again: a section being rewritten is skipped this time
            return ReadUInt64(all, 24) == 1 && ReadUInt64(all, 16) == size ? bytes : null;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or EndOfStreamException
                                      or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static ulong ReadUInt64(byte[] b, int at) => (ulong)b[at] | (ulong)b[at + 1] << 8 | (ulong)b[at + 2] << 16
        | (ulong)b[at + 3] << 24 | (ulong)b[at + 4] << 32 | (ulong)b[at + 5] << 40 | (ulong)b[at + 6] << 48
        | (ulong)b[at + 7] << 56;
}
