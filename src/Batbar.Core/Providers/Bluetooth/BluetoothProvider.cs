using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace Batbar.Core.Providers.Bluetooth;

/// <summary>
/// Standard Bluetooth, works for every brand:
/// 1) the battery level Windows already publishes on the device (what Settings shows);
/// 2) for connected Bluetooth LE devices not covered by 1), a direct read of the GATT Battery Service (0x180F).
/// </summary>
public sealed class BluetoothProvider : IBatteryProvider
{
    // DEVPKEY_Bluetooth_Battery: battery % that Windows stores on the device node.
    private const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    public string Name => "Bluetooth";

    public IReadOnlyList<DeviceBattery> ReadAll(CancellationToken cancellationToken) =>
        ReadAllAsync(cancellationToken).GetAwaiter().GetResult();

    private async Task<IReadOnlyList<DeviceBattery>> ReadAllAsync(CancellationToken ct)
    {
        var result = new List<DeviceBattery>();

        // Without a Bluetooth radio there is nothing to do (and some calls below would just time out).
        var paired = await PairedDevicesAsync(ct);
        if (paired.Count == 0) return result;

        // 1) Battery published by Windows.
        try
        {
            var nodes = await DeviceInformation
                .FindAllAsync("", new[] { BatteryProperty }, DeviceInformationKind.Device)
                .AsTask(ct).WaitAsync(TimeSpan.FromSeconds(30), ct);

            foreach (var node in nodes)
            {
                if (!node.Properties.TryGetValue(BatteryProperty, out var value) || value is null) continue;
                var name = node.Name;
                var match = paired.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (match is null) continue; // ignore stale nodes of devices no longer paired

                result.Add(new DeviceBattery($"bt:{match.Address:X12}", name, match.Kind,
                    Math.Clamp(Convert.ToInt32(value), 0, 100), ChargingState.Unknown, match.Connected, Name, "Windows battery property"));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("Bluetooth: reading Windows battery property failed", ex);
        }

        // 2) Bluetooth LE devices not covered above: ask the device (GATT).
        foreach (var le in paired.Where(p => p.IsLowEnergy))
        {
            ct.ThrowIfCancellationRequested();
            var id = $"bt:{le.Address:X12}";
            if (result.Any(r => r.Id == id)) continue;

            int? percent = null;
            var detail = "battery not readable";
            if (le.Connected)
            {
                try
                {
                    percent = await ReadGattBatteryAsync(le.DeviceId, ct);
                    if (percent is not null) detail = "GATT 0x180F";
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Warn($"Bluetooth: GATT read failed for {le.Name}: {ex.Message}");
                }
            }

            result.Add(new DeviceBattery(id, le.Name, le.Kind, percent, ChargingState.Unknown, le.Connected, Name, detail));
        }

        // Classic devices that Windows did not give a battery for: show them with "?" when connected.
        foreach (var classic in paired.Where(p => !p.IsLowEnergy && p.Connected))
        {
            var id = $"bt:{classic.Address:X12}";
            if (result.Any(r => r.Id == id)) continue;
            result.Add(new DeviceBattery(id, classic.Name, classic.Kind, null, ChargingState.Unknown, true, Name, "battery not reported"));
        }

        return result;
    }

    private sealed record PairedDevice(string DeviceId, string Name, ulong Address, bool IsLowEnergy, bool Connected, DeviceKind Kind);

    private static async Task<List<PairedDevice>> PairedDevicesAsync(CancellationToken ct)
    {
        var list = new List<PairedDevice>();

        try
        {
            foreach (var info in await DeviceInformation
                         .FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true))
                         .AsTask(ct).WaitAsync(Timeout, ct))
            {
                try
                {
                    using var dev = await BluetoothDevice.FromIdAsync(info.Id).AsTask(ct).WaitAsync(Timeout, ct);
                    if (dev is null) continue;
                    list.Add(new PairedDevice(info.Id, dev.Name, dev.BluetoothAddress, false,
                        dev.ConnectionStatus == BluetoothConnectionStatus.Connected, ClassicKind(dev)));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Warn($"Bluetooth: cannot open {info.Name}: {ex.Message}");
                }
            }

            foreach (var info in await DeviceInformation
                         .FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true))
                         .AsTask(ct).WaitAsync(Timeout, ct))
            {
                try
                {
                    using var dev = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(ct).WaitAsync(Timeout, ct);
                    if (dev is null) continue;
                    list.Add(new PairedDevice(info.Id, dev.Name, dev.BluetoothAddress, true,
                        dev.ConnectionStatus == BluetoothConnectionStatus.Connected, LowEnergyKind(dev)));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Warn($"Bluetooth: cannot open {info.Name}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("Bluetooth: listing paired devices failed", ex);
        }

        return list;
    }

    private static async Task<int?> ReadGattBatteryAsync(string deviceId, CancellationToken ct)
    {
        using var dev = await BluetoothLEDevice.FromIdAsync(deviceId).AsTask(ct).WaitAsync(Timeout, ct);
        if (dev is null) return null;

        var services = await dev.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached)
            .AsTask(ct).WaitAsync(Timeout, ct);
        try
        {
            if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0) return null;

            var chars = await services.Services[0]
                .GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached)
                .AsTask(ct).WaitAsync(Timeout, ct);
            if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0) return null;

            var read = await chars.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached)
                .AsTask(ct).WaitAsync(Timeout, ct);
            if (read.Status != GattCommunicationStatus.Success) return null;

            return Math.Clamp((int)DataReader.FromBuffer(read.Value).ReadByte(), 0, 100);
        }
        finally
        {
            foreach (var s in services.Services) s.Dispose();
        }
    }

    private static DeviceKind ClassicKind(BluetoothDevice dev)
    {
        // Class of Device: bits 8-12 major class, bits 2-7 minor class.
        var raw = dev.ClassOfDevice.RawValue;
        var major = (raw >> 8) & 0x1F;
        var minor = (raw >> 2) & 0x3F;
        switch (major)
        {
            case 0x04: // audio/video
                return DeviceKind.Headset;
            case 0x05: // peripheral: bit 4 keyboard, bit 5 pointing device, low bits 1 joystick / 2 gamepad
                if ((minor & 0x20) != 0) return DeviceKind.Mouse;
                if ((minor & 0x10) != 0) return DeviceKind.Keyboard;
                if ((minor & 0x0F) is 1 or 2) return DeviceKind.Controller;
                break;
        }
        return GuessKind(dev.Name);
    }

    private static DeviceKind LowEnergyKind(BluetoothLEDevice dev)
    {
        var appearance = dev.Appearance;
        if (appearance is not null && appearance.Category == BluetoothLEAppearanceCategories.HumanInterfaceDevice)
        {
            if (appearance.SubCategory == BluetoothLEAppearanceSubcategories.Keyboard) return DeviceKind.Keyboard;
            if (appearance.SubCategory == BluetoothLEAppearanceSubcategories.Mouse) return DeviceKind.Mouse;
            if (appearance.SubCategory == BluetoothLEAppearanceSubcategories.Gamepad ||
                appearance.SubCategory == BluetoothLEAppearanceSubcategories.Joystick) return DeviceKind.Controller;
        }
        return GuessKind(dev.Name);
    }

    private static DeviceKind GuessKind(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("mouse")) return DeviceKind.Mouse;
        if (n.Contains("keyboard") || n.Contains("keys")) return DeviceKind.Keyboard;
        if (n.Contains("headset") || n.Contains("headphone") || n.Contains("buds") || n.Contains("airpods") || n.Contains("wh-")) return DeviceKind.Headset;
        if (n.Contains("controller") || n.Contains("gamepad") || n.Contains("dualsense")) return DeviceKind.Controller;
        return DeviceKind.Unknown;
    }

    public void Dispose()
    {
    }
}
