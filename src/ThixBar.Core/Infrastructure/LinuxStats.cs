using System.Globalization;

namespace ThixBar.Core.Infrastructure;

/// <summary>The values of Linux: files of the kernel in /proc and /sys, for everybody to read.</summary>
internal static class LinuxStats
{
    /// <summary>The first line of /proc/stat: user, nice, system, idle, iowait, irq, softirq, steal (guests are part of user).</summary>
    public static (ulong Idle, ulong Total) CpuTicks()
    {
        var ticks = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(text => ulong.Parse(text, CultureInfo.InvariantCulture)).ToArray();
        return (ticks[3] + ticks[4], ticks.Aggregate(0UL, (sum, value) => sum + value));
    }

    public static MemoryState Memory()
    {
        var (total, available) = (0L, 0L);
        foreach (var line in File.ReadLines("/proc/meminfo"))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            _ = parts[0] switch { "MemTotal:" => total = long.Parse(parts[1], CultureInfo.InvariantCulture) * 1024, "MemAvailable:" => available = long.Parse(parts[1], CultureInfo.InvariantCulture) * 1024, _ => 0 };
        }

        return new MemoryState(total, total - available);
    }

    public static BatteryState? Battery()
    {
        if (!Directory.Exists("/sys/class/power_supply"))
        {
            return null;
        }

        var supplies = Directory.GetDirectories("/sys/class/power_supply");
        // a mouse or a keyboard has a battery, too: its scope is "Device"
        if (supplies.FirstOrDefault(supply => Read(supply, "type") == "Battery" && Read(supply, "scope") != "Device") is not { } battery || !int.TryParse(Read(battery, "capacity"), out var percent))
        {
            return null;
        }

        var status = Read(battery, "status");
        var (left, use) = (Number(battery, "energy_now") ?? Number(battery, "charge_now"), Number(battery, "power_now") ?? Number(battery, "current_now"));
        TimeSpan? remaining = status == "Discharging" && left is { } amount && use is > 0 ? TimeSpan.FromHours(amount / use.Value) : null;
        return new BatteryState(percent, status != "Discharging", status == "Charging", remaining);
    }

    /// <summary>The sensor of the processor (Intel, AMD, ARM), else the warmest thermal zone.</summary>
    public static double? CpuTemperature()
    {
        if (Directory.Exists("/sys/class/hwmon") && Directory.GetDirectories("/sys/class/hwmon").FirstOrDefault(chip => Read(chip, "name") is "coretemp" or "k10temp" or "zenpower" or "cpu_thermal") is { } processor
            && Number(processor, "temp1_input") is { } value)
        {
            return value / 1000;
        }

        return Directory.Exists("/sys/class/thermal") ? Directory.GetDirectories("/sys/class/thermal", "thermal_zone*").Select(zone => Number(zone, "temp") / 1000).Where(degrees => degrees is > 0 and < 150).Max() : null;
    }

    private static string Read(string folder, string name)
    {
        try
        {
            return File.ReadAllText(Path.Combine(folder, name)).Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static double? Number(string folder, string name) => double.TryParse(Read(folder, name), CultureInfo.InvariantCulture, out var value) ? value : null;
}
