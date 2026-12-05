using Batbar.Core.Models;

namespace Batbar.Core.Providers;

/// <summary>
/// An "adapter" that knows how to find one family of devices and read their battery.
/// To support a new brand, add a new implementation: nothing else has to change.
/// </summary>
public interface IBatteryProvider : IDisposable
{
    /// <summary>Short name, shown in diagnostics.</summary>
    string Name { get; }

    /// <summary>
    /// Finds this provider's devices and reads their battery.
    /// Called periodically and on device changes, always from a background thread.
    /// May block (HID I/O is synchronous); the monitor applies a timeout.
    /// </summary>
    IReadOnlyList<DeviceBattery> ReadAll(CancellationToken cancellationToken);

    /// <summary>
    /// Cheap check, called every few seconds so that a device turned on/off shows up quickly.
    /// Must only do work that costs (almost) nothing: e.g. re-check devices that are known but off.
    /// Returns the provider's full list (cached entries for what it did not re-read),
    /// or null if the provider has no quick check (its last full result is kept).
    /// </summary>
    IReadOnlyList<DeviceBattery>? QuickRead(CancellationToken cancellationToken) => null;
}
