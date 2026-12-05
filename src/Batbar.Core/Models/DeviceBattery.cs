namespace Batbar.Core.Models;

public enum DeviceKind
{
    Unknown,
    Mouse,
    Keyboard,
    Headset,
    Controller,
}

public enum ChargingState
{
    Unknown,
    Discharging,
    Charging,
    Full,
}

/// <summary>
/// One wireless device as seen by a provider. Every provider returns this same shape,
/// so the UI never needs to know where the data came from.
/// </summary>
/// <param name="Id">Stable id (survives restarts), used to store per-device settings.</param>
/// <param name="Name">Name reported by the device.</param>
/// <param name="Kind">Device type, used to pick the icon.</param>
/// <param name="Percent">0-100, or null when the battery cannot be read ("?").</param>
/// <param name="Charging">Charging state, when the device reports it.</param>
/// <param name="Connected">False when the device is known but currently off / out of range.</param>
/// <param name="Provider">Name of the provider that produced this entry (for diagnostics).</param>
/// <param name="Detail">Free text for diagnostics (protocol, raw voltage, ...).</param>
public sealed record DeviceBattery(
    string Id,
    string Name,
    DeviceKind Kind,
    int? Percent,
    ChargingState Charging,
    bool Connected,
    string Provider,
    string Detail = "");
