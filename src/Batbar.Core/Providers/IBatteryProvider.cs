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
}
