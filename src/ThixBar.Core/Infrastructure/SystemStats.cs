using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace ThixBar.Core.Infrastructure;

/// <summary>A value of this computer that could not be read here, in words.</summary>
public sealed class UnavailableException(string message) : Exception(message);

/// <summary>The memory of the computer (bytes).</summary>
public sealed record MemoryState(long Total, long Used)
{
    public double Percent => Total > 0 ? 100.0 * Used / Total : 0;
}

/// <summary>The battery: charge (percent), on mains power, charging, the time left (null: unknown).</summary>
public sealed record BatteryState(double Percent, bool OnPower, bool Charging, TimeSpan? Remaining);

/// <summary>A disk: size and free space (bytes).</summary>
public sealed record DiskState(string Name, long Total, long Free)
{
    public long Used => Total - Free;

    public double UsedPercent => Total > 0 ? 100.0 * Used / Total : 0;
}

/// <summary>The network throughput (bytes per second down and up) since the last reading.</summary>
public sealed record NetworkState(double ReceivedPerSecond, double SentPerSecond, string Adapter);

/// <summary>
/// The values of this computer for the system widgets – without administrator rights, without a driver:
///   Windows: processor load from GetSystemTimes, the temperature of the ACPI thermal zones (performance counter "Thermal Zone Information",
///            the value the firmware reports – not every computer has one), memory (GlobalMemoryStatusEx), battery (GetSystemPowerStatus).
///   macOS:   processor load and memory from the Mach host statistics (memory "used" as Activity Monitor counts it: app memory + wired +
///            compressed), battery from pmset; the temperature is not offered (macOS gives it only with administrator rights).
///   Both:    network throughput from the interface counters, disks from DriveInfo, uptime.
/// Load and throughput are differences: the first reading after the start measures over a short moment. Tests replace everything (<see cref="ForTests"/>).
/// </summary>
internal static partial class SystemStats
{
    private static readonly object Gate = new();
    private static (ulong Idle, ulong Total, DateTime When)? _lastCpu;
    private static (double Load, DateTime When)? _lastLoad;
    private static readonly Dictionary<string, (long Received, long Sent, DateTime When)> LastNetwork = [];
    private static readonly Dictionary<string, (NetworkState State, DateTime When)> LastRates = [];

    /// <summary>Tests: the values instead of the computer's (null: the real ones).</summary>
    internal static SystemStatsFake? ForTests { get; set; }

    /// <summary>The processor load in percent (all cores together).</summary>
    public static double CpuLoad()
    {
        if (ForTests is { } fake)
        {
            return fake.CpuLoad;
        }

        lock (Gate)
        {
            // several widgets (and the form) read at once: one measurement for all of them within a second – and the ticks are read under
            // the lock, so they are never older than the last ones (an unsigned difference would turn into 100 %)
            var now = DateTime.UtcNow;
            if (_lastLoad is { } recent && (now - recent.When).TotalSeconds < 0.9)
            {
                return recent.Load;
            }

            var first = CpuTicks();
            if (_lastCpu is not { } last || (now - last.When).TotalSeconds > 300)
            {
                Thread.Sleep(250);
                last = (first.Idle, first.Total, now);
                first = CpuTicks();
                now = DateTime.UtcNow;
            }

            if (first.Total <= last.Total || first.Idle < last.Idle)
            {
                return _lastLoad?.Load ?? 0;
            }

            var total = first.Total - last.Total;
            var idle = first.Idle - last.Idle;
            var load = Math.Clamp(100.0 * (total - Math.Min(idle, total)) / total, 0, 100);
            _lastCpu = (first.Idle, first.Total, now);
            _lastLoad = (load, now);
            return load;
        }
    }

    /// <summary>The temperature of the processor (°C).</summary>
    public static double CpuTemperature()
    {
        if (ForTests is { } fake)
        {
            return fake.CpuTemperature ?? throw new UnavailableException(T("Dieser Computer meldet keine Temperatur.", "This computer reports no temperature."));
        }

        if (OperatingSystem.IsWindows())
        {
            return WindowsThermalZone();
        }

        if (OperatingSystem.IsLinux())
        {
            return LinuxStats.CpuTemperature() ?? throw new UnavailableException(T("Dieser Computer meldet keine Temperatur.", "This computer reports no temperature."));
        }

        throw new UnavailableException(T("Auf dem Mac gibt macOS die Temperatur nur mit Administratorrechten heraus – ThixBar liest sie nicht.", "On a Mac, macOS gives out the temperature only with administrator rights – ThixBar does not read it."));
    }

    public static MemoryState Memory()
    {
        if (ForTests is { } fake)
        {
            return fake.Memory;
        }

        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status))
            {
                throw new UnavailableException(T("Der Speicher ließ sich nicht lesen.", "The memory could not be read."));
            }

            return new MemoryState((long)status.TotalPhys, (long)(status.TotalPhys - status.AvailPhys));
        }

        if (OperatingSystem.IsMacOS())
        {
            return MacMemory();
        }

        if (OperatingSystem.IsLinux())
        {
            return LinuxStats.Memory();
        }

        throw new UnavailableException(T("Auf diesem System nicht verfügbar.", "Not available on this system."));
    }

    /// <summary>The battery, or null when the computer has none.</summary>
    public static BatteryState? Battery()
    {
        if (ForTests is { } fake)
        {
            return fake.Battery;
        }

        if (OperatingSystem.IsWindows())
        {
            if (!GetSystemPowerStatus(out var status) || (status.BatteryFlag & 128) != 0 || status.BatteryLifePercent == 255)
            {
                return null;
            }

            TimeSpan? remaining = status.BatteryLifeTime is > 0 and < int.MaxValue ? TimeSpan.FromSeconds(status.BatteryLifeTime) : null;
            return new BatteryState(status.BatteryLifePercent, status.ACLineStatus == 1, (status.BatteryFlag & 8) != 0, remaining);
        }

        if (OperatingSystem.IsMacOS())
        {
            return MacBattery();
        }

        return OperatingSystem.IsLinux() ? LinuxStats.Battery() : null;
    }

    /// <summary>A disk ("C:\", "/"; empty: the system disk).</summary>
    public static DiskState Disk(string target)
    {
        if (ForTests is { } fake)
        {
            return fake.Disk with { Name = target.Length > 0 ? target : fake.Disk.Name };
        }

        var root = target.Length > 0 ? target : OperatingSystem.IsWindows() ? Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\" : "/";
        try
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady)
            {
                throw new UnavailableException(F("Das Laufwerk {0} ist nicht bereit.", "The drive {0} is not ready.", root));
            }

            return new DiskState(drive.Name, drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            throw new UnavailableException(F("Das Laufwerk {0} gibt es nicht ({1}).", "The drive {0} does not exist ({1}).", root, exception.Message));
        }
    }

    /// <summary>
    /// The drives of this computer worth a value: Windows the fixed drives that are ready (C:, D: …), macOS the start disk and the volumes
    /// in /Volumes (no system or disk image volumes), Linux "/", "/home" and what is mounted in /media, /run/media and /mnt.
    /// </summary>
    public static IReadOnlyList<DiskState> Drives()
    {
        if (ForTests is { } fake)
        {
            return fake.Drives;
        }

        var drives = new List<DiskState>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                // the kind first: a network or optical drive is never asked whether it is ready (that can take many seconds)
                var keep = OperatingSystem.IsWindows()
                    ? drive.DriveType == DriveType.Fixed
                    : OperatingSystem.IsLinux() ? drive.Name is "/" or "/home" || new[] { "/media/", "/run/media/", "/mnt/" }.Any(place => drive.Name.StartsWith(place, StringComparison.Ordinal)) && drive.DriveType is not (DriveType.Network or DriveType.CDRom)
                    : (drive.Name == "/" || drive.Name.StartsWith("/Volumes/", StringComparison.Ordinal))
                      && drive.DriveType is not (DriveType.Network or DriveType.CDRom)
                      && drive.DriveFormat is not ("autofs" or "devfs" or "smbfs" or "afpfs" or "nfs" or "webdav" or "cifs");
                if (keep && drive.IsReady && drive.TotalSize >= 512L * 1024 * 1024)
                {
                    drives.Add(new DiskState(drive.Name, drive.TotalSize, drive.AvailableFreeSpace));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // a drive that went away while asking
            }
        }

        return drives;
    }

    /// <summary>The throughput of an adapter (by name) or of every active one together (empty).</summary>
    public static NetworkState Network(string adapter)
    {
        if (ForTests is { } fake)
        {
            return fake.Network;
        }

        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up
                              && network.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
            .Where(network => adapter.Length == 0 || string.Equals(network.Name, adapter, StringComparison.OrdinalIgnoreCase)
                                                  || string.Equals(network.Description, adapter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (adapter.Length > 0 && interfaces.Count == 0)
        {
            throw new UnavailableException(F("Den Netzwerkadapter „{0}“ gibt es nicht (oder er ist nicht verbunden).", "The network adapter “{0}” does not exist (or it is not connected).", adapter));
        }

        long received = 0, sent = 0;
        foreach (var network in interfaces)
        {
            try
            {
                var statistics = network.GetIPStatistics();
                received += statistics.BytesReceived;
                sent += statistics.BytesSent;
            }
            catch (Exception exception) when (exception is NetworkInformationException or PlatformNotSupportedException)
            {
                // an adapter without counters adds nothing
            }
        }

        var key = adapter.Length > 0 ? adapter : "*";
        var now = DateTime.UtcNow;
        lock (Gate)
        {
            // several values (download, upload) and several widgets read the same adapter at once: one measurement for all of them
            if (LastRates.TryGetValue(key, out var recent) && (now - recent.When).TotalSeconds < 0.9)
            {
                return recent.State;
            }

            if (!LastNetwork.TryGetValue(key, out var last) || (now - last.When).TotalSeconds > 300)
            {
                LastNetwork[key] = (received, sent, now);
                return new NetworkState(0, 0, interfaces.Count == 1 ? interfaces[0].Name : T("Alle Adapter", "All adapters"));
            }

            LastNetwork[key] = (received, sent, now);
            var seconds = Math.Max(0.2, (now - last.When).TotalSeconds);
            var state = new NetworkState(Math.Max(0, received - last.Received) / seconds, Math.Max(0, sent - last.Sent) / seconds,
                interfaces.Count == 1 ? interfaces[0].Name : T("Alle Adapter", "All adapters"));
            LastRates[key] = (state, now);
            return state;
        }
    }

    /// <summary>The time since the computer started.</summary>
    public static TimeSpan Uptime()
    {
        if (ForTests is { } fake)
        {
            return fake.Uptime;
        }

        if (OperatingSystem.IsMacOS() && MacBootTime() is { } boot)
        {
            return DateTimeOffset.UtcNow - boot;
        }

        return TimeSpan.FromMilliseconds(Environment.TickCount64);
    }

    // ---- Processor ticks ----------------------------------------------------------------------------------------------

    private static (ulong Idle, ulong Total) CpuTicks()
    {
        if (OperatingSystem.IsWindows())
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user))
            {
                throw new UnavailableException(T("Die Prozessorlast ließ sich nicht lesen.", "The processor load could not be read."));
            }

            // kernel time includes the idle time
            return (idle, kernel + user);
        }

        if (OperatingSystem.IsMacOS())
        {
            var ticks = new uint[4];
            var count = 4u;
            if (host_statistics(mach_host_self(), 3, ticks, ref count) != 0)
            {
                throw new UnavailableException(T("Die Prozessorlast ließ sich nicht lesen.", "The processor load could not be read."));
            }

            // user, system, idle, nice
            return (ticks[2], (ulong)ticks[0] + ticks[1] + ticks[2] + ticks[3]);
        }

        if (OperatingSystem.IsLinux())
        {
            return LinuxStats.CpuTicks();
        }

        throw new UnavailableException(T("Auf diesem System nicht verfügbar.", "Not available on this system."));
    }

    // ---- Windows ------------------------------------------------------------------------------------------------------

    [SupportedOSPlatform("windows")]
    private static double WindowsThermalZone()
    {
        foreach (var (path, toCelsius) in new (string, Func<double, double>)[]
                 {
                     (@"\Thermal Zone Information(*)\High Precision Temperature", value => value / 10 - 273.15),
                     (@"\Thermal Zone Information(*)\Temperature", value => value - 273.15),
                 })
        {
            var values = PdhValues(path);
            var celsius = values.Select(toCelsius).Where(value => value is > 5 and < 125).ToList();
            if (celsius.Count > 0)
            {
                return celsius.Max();
            }
        }

        throw new UnavailableException(T("Dieser Computer meldet keine Temperatur (die Firmware hat keine Thermozone).", "This computer reports no temperature (the firmware has no thermal zone)."));
    }

    [SupportedOSPlatform("windows")]
    private static List<double> PdhValues(string path)
    {
        var values = new List<double>();
        if (PdhOpenQueryW(null, IntPtr.Zero, out var query) != 0)
        {
            return values;
        }

        try
        {
            if (PdhAddEnglishCounterW(query, path, IntPtr.Zero, out var counter) != 0 || PdhCollectQueryData(query) != 0)
            {
                return values;
            }

            uint size = 0;
            const uint formatDouble = 0x200;
            var status = PdhGetFormattedCounterArrayW(counter, formatDouble, ref size, out var count, IntPtr.Zero);
            if (status != unchecked((int)0x800007D2) || size == 0)
            {
                return values;
            }

            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, formatDouble, ref size, out count, buffer) != 0)
                {
                    return values;
                }

                // PDH_FMT_COUNTERVALUE_ITEM_W: name pointer, then PDH_FMT_COUNTERVALUE (status, the value 8-byte aligned)
                var itemSize = IntPtr.Size == 8 ? 24 : 16;
                var valueOffset = IntPtr.Size == 8 ? 16 : 8;
                var statusOffset = IntPtr.Size;
                for (var index = 0; index < count; index++)
                {
                    var item = buffer + index * itemSize;
                    if (Marshal.ReadInt32(item + statusOffset) is 0 or 1)
                    {
                        values.Add(BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + valueOffset)));
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            PdhCloseQuery(query);
        }

        return values;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [LibraryImport("pdh.dll")]
    private static partial int PdhCollectQueryData(IntPtr query);

    [LibraryImport("pdh.dll")]
    private static partial int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);

    [LibraryImport("pdh.dll")]
    private static partial int PdhCloseQuery(IntPtr query);

    // ---- macOS --------------------------------------------------------------------------------------------------------

    [SupportedOSPlatform("macos")]
    private static MemoryState MacMemory()
    {
        var total = SysctlLong("hw.memsize");
        var pageSize = SysctlLong("hw.pagesize");
        var statistics = new uint[38];
        var count = 38u;
        if (host_statistics64(mach_host_self(), 4, statistics, ref count) != 0 || total <= 0 || pageSize <= 0)
        {
            throw new UnavailableException(T("Der Speicher ließ sich nicht lesen.", "The memory could not be read."));
        }

        // vm_statistics64 in natural_t units: wire_count [3], purgeable_count [22], compressor_page_count [32], internal_page_count [35]
        var wired = statistics[3];
        var purgeable = statistics[22];
        var compressed = statistics[32];
        var internalPages = statistics[35];
        var used = ((long)internalPages - purgeable + wired + compressed) * pageSize;
        return new MemoryState(total, Math.Clamp(used, 0, total));
    }

    [SupportedOSPlatform("macos")]
    private static BatteryState? MacBattery()
    {
        var result = ProcessRunner.Run("/usr/bin/pmset", ["-g", "batt"], TimeSpan.FromSeconds(5));
        return result.Succeeded ? ParsePmset(result.Output) : null;
    }

    /// <summary>The answer of <c>pmset -g batt</c> ("Now drawing from 'AC Power' … 85%; charging; 1:23 remaining").</summary>
    internal static BatteryState? ParsePmset(string output)
    {
        var match = PmsetLine().Match(output);
        if (!match.Success)
        {
            return null;
        }

        var percent = double.Parse(match.Groups["percent"].Value, CultureInfo.InvariantCulture);
        var state = match.Groups["state"].Value.Trim().ToLowerInvariant();
        TimeSpan? remaining = match.Groups["hours"].Success
            ? new TimeSpan(int.Parse(match.Groups["hours"].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups["minutes"].Value, CultureInfo.InvariantCulture), 0)
            : null;
        var onPower = output.Contains("'AC Power'", StringComparison.Ordinal);
        return new BatteryState(percent, onPower, state is "charging" or "finishing charge", remaining is { TotalMinutes: > 0 } ? remaining : null);
    }

    [GeneratedRegex(@"(?<percent>\d{1,3})%;\s*(?<state>[^;]+);(?:\s*(?<hours>\d+):(?<minutes>\d{2}) remaining)?")]
    private static partial Regex PmsetLine();

    [SupportedOSPlatform("macos")]
    private static DateTimeOffset? MacBootTime()
    {
        var buffer = new long[2];
        nint size = 16;
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            if (sysctlbyname("kern.boottime", handle.AddrOfPinnedObject(), ref size, IntPtr.Zero, 0) != 0 || buffer[0] <= 0)
            {
                return null;
            }

            return DateTimeOffset.FromUnixTimeSeconds(buffer[0]);
        }
        finally
        {
            handle.Free();
        }
    }

    [SupportedOSPlatform("macos")]
    private static long SysctlLong(string name)
    {
        var buffer = new long[1];
        nint size = 8;
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            return sysctlbyname(name, handle.AddrOfPinnedObject(), ref size, IntPtr.Zero, 0) == 0 ? size == 4 ? (int)buffer[0] : buffer[0] : 0;
        }
        finally
        {
            handle.Free();
        }
    }

    [LibraryImport("/usr/lib/libSystem.dylib")]
    private static partial uint mach_host_self();

    [LibraryImport("/usr/lib/libSystem.dylib")]
    private static partial int host_statistics(uint host, int flavor, [Out] uint[] info, ref uint count);

    [LibraryImport("/usr/lib/libSystem.dylib")]
    private static partial int host_statistics64(uint host, int flavor, [Out] uint[] info, ref uint count);

    [LibraryImport("/usr/lib/libSystem.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sysctlbyname(string name, IntPtr oldValue, ref nint oldLength, IntPtr newValue, nint newLength);
}

/// <summary>The values tests give instead of the computer's.</summary>
internal sealed record SystemStatsFake
{
    public double CpuLoad { get; init; } = 23;

    public double? CpuTemperature { get; init; } = 52;

    public MemoryState Memory { get; init; } = new(16L * 1024 * 1024 * 1024, 11L * 1024 * 1024 * 1024);

    public BatteryState? Battery { get; init; } = new(84, false, false, TimeSpan.FromMinutes(205));

    public DiskState Disk { get; init; } = new(@"C:\", 1_000_204_886_016, 312_400_000_000);

    public IReadOnlyList<DiskState> Drives { get; init; } = [new(@"C:\", 1_000_204_886_016, 312_400_000_000), new(@"D:\", 4_000_787_030_016, 2_950_000_000_000)];

    public NetworkState Network { get; init; } = new(15_575_000, 2_975_000, "Ethernet");

    public TimeSpan Uptime { get; init; } = new(12, 4, 37, 0);
}
