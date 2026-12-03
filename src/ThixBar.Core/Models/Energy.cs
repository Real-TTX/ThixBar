namespace ThixBar.Core.Models;

/// <summary>
/// The energy of a home as the energy dashboard of Home Assistant knows it – read from what the person set up there, nothing to configure here:
/// the power now (kW) and the energy of today (kWh) of the grid, the sun, the battery and the home, the flows between them (worked out like Home
/// Assistant does), the charge of the battery, gas, water and the devices.
/// </summary>
public sealed record EnergyFlow
{
    public bool HasGrid { get; init; }

    public bool HasSolar { get; init; }

    public bool HasBattery { get; init; }

    /// <summary>Power sensors are set up (Home Assistant 2025.12 and later): <see cref="Now"/> holds the power of this moment.</summary>
    public bool HasLive { get; init; }

    /// <summary>The statistics of today could be read: <see cref="Today"/> holds the energy since midnight.</summary>
    public bool HasToday { get; init; }

    /// <summary>The power of this moment (kW).</summary>
    public EnergyFigures Now { get; init; } = new();

    /// <summary>The energy since midnight (kWh).</summary>
    public EnergyFigures Today { get; init; } = new();

    /// <summary>The charge of the battery (%), when Home Assistant knows it.</summary>
    public double? BatteryLevel { get; init; }

    public double? GasToday { get; init; }

    public string GasUnit { get; init; } = "";

    public double? WaterToday { get; init; }

    public string WaterUnit { get; init; } = "";

    /// <summary>The devices of the dashboard, the ones using most first: their power now (kW) and energy today (kWh).</summary>
    public IReadOnlyList<EnergyDevice> Devices { get; init; } = [];
}

/// <summary>
/// The figures of one moment (kW) or of a time (kWh): what each source gives and takes, what the home uses, and the flows between them.
/// </summary>
public sealed record EnergyFigures
{
    public double Solar { get; init; }

    public double GridImport { get; init; }

    public double GridExport { get; init; }

    /// <summary>The battery gives (discharges).</summary>
    public double BatteryOut { get; init; }

    /// <summary>The battery takes (charges).</summary>
    public double BatteryIn { get; init; }

    /// <summary>What the home uses.</summary>
    public double Home { get; init; }

    public double SolarToHome { get; init; }

    public double SolarToGrid { get; init; }

    public double SolarToBattery { get; init; }

    public double GridToHome { get; init; }

    public double GridToBattery { get; init; }

    public double BatteryToHome { get; init; }

    public double BatteryToGrid { get; init; }
}

/// <summary>A device of the energy dashboard (a washing machine, a heat pump): its power now (kW) and energy of today (kWh), when known.</summary>
public sealed record EnergyDevice(string Name, double? Power, double? Today);
