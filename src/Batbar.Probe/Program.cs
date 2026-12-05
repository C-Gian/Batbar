// batbar phase 0: lists devices and tries to read their battery in several ways.
using System.Text.RegularExpressions;
using Batbar.Probe;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Storage.Streams;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// Device property where Windows stores the battery level it already knows
// (the same number shown in Settings > Bluetooth & other devices).
const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
var timeout = TimeSpan.FromSeconds(8);

// ---------------------------------------------------------------
// 0) Is there a Bluetooth radio, and is it on?
// ---------------------------------------------------------------
Console.WriteLine("=== 0) PC Bluetooth radio ===");
try
{
    var radios = await Radio.GetRadiosAsync().AsTask().WaitAsync(timeout);
    var bt = radios.Where(r => r.Kind == RadioKind.Bluetooth).ToList();
    if (bt.Count == 0) Console.WriteLine("  (no Bluetooth radio found)");
    foreach (var r in bt) Console.WriteLine($"  {r.Name,-40} {r.State}");
}
catch (Exception ex)
{
    Console.WriteLine($"  ERROR: {ex.Message}");
}

// ---------------------------------------------------------------
// 1) Battery published by Windows on PnP devices
// ---------------------------------------------------------------
Console.WriteLine();
Console.WriteLine("=== 1) Battery known to Windows (device property) ===");
try
{
    var all = await DeviceInformation
        .FindAllAsync("", new[] { BatteryProperty }, DeviceInformationKind.Device)
        .AsTask().WaitAsync(TimeSpan.FromSeconds(30));

    var found = 0;
    foreach (var d in all)
    {
        if (d.Properties.TryGetValue(BatteryProperty, out var value) && value is not null)
        {
            Console.WriteLine($"  {d.Name,-40} {Convert.ToInt32(value),3}%");
            found++;
        }
    }
    if (found == 0) Console.WriteLine("  (no device with a published battery level)");
}
catch (Exception ex)
{
    Console.WriteLine($"  ERROR: {ex.Message}");
}

// ---------------------------------------------------------------
// 2) Paired classic Bluetooth devices
// ---------------------------------------------------------------
Console.WriteLine();
Console.WriteLine("=== 2) Paired classic Bluetooth devices ===");
try
{
    var classic = await DeviceInformation
        .FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true))
        .AsTask().WaitAsync(timeout);

    if (classic.Count == 0) Console.WriteLine("  (none)");
    foreach (var d in classic)
    {
        try
        {
            using var dev = await BluetoothDevice.FromIdAsync(d.Id).AsTask().WaitAsync(timeout);
            var status = dev is null ? "not accessible" : Describe(dev.ConnectionStatus);
            Console.WriteLine($"  {d.Name,-40} {status}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  {d.Name,-40} ERROR: {ex.Message}");
        }
    }
}
catch (Exception ex)
{
    Console.WriteLine($"  ERROR: {ex.Message}");
}

// ---------------------------------------------------------------
// 3) Paired Bluetooth LE devices: ask the device directly (GATT 0x180F)
// ---------------------------------------------------------------
Console.WriteLine();
Console.WriteLine("=== 3) Paired Bluetooth LE devices (direct GATT read) ===");
try
{
    var le = await DeviceInformation
        .FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true))
        .AsTask().WaitAsync(timeout);

    if (le.Count == 0) Console.WriteLine("  (none)");
    foreach (var d in le)
    {
        try
        {
            using var dev = await BluetoothLEDevice.FromIdAsync(d.Id).AsTask().WaitAsync(timeout);
            if (dev is null)
            {
                Console.WriteLine($"  {d.Name,-40} not accessible");
                continue;
            }
            if (dev.ConnectionStatus != BluetoothConnectionStatus.Connected)
            {
                Console.WriteLine($"  {d.Name,-40} {Describe(dev.ConnectionStatus)}");
                continue;
            }
            Console.WriteLine($"  {d.Name,-40} {await ReadGattBattery(dev)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  {d.Name,-40} ERROR: {ex.Message}");
        }
    }
}
catch (Exception ex)
{
    Console.WriteLine($"  ERROR: {ex.Message}");
}

// ---------------------------------------------------------------
// 4) USB input devices (HID): proprietary USB receivers show up here
// ---------------------------------------------------------------
Console.WriteLine();
Console.WriteLine("=== 4) USB input devices (HID), grouped by vendor/product ===");
try
{
    const string hidSelector = "System.Devices.InterfaceClassGuid:=\"{4D1E55B2-F16F-11CF-88CB-001111000030}\"";
    var hid = await DeviceInformation.FindAllAsync(hidSelector).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
    var vidPid = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);

    var groups = hid
        .Select(d => (Match: vidPid.Match(d.Id), d.Name))
        .Where(x => x.Match.Success)
        .GroupBy(x => (Vid: x.Match.Groups[1].Value.ToUpperInvariant(), Pid: x.Match.Groups[2].Value.ToUpperInvariant()))
        .OrderBy(g => g.Key.Vid).ThenBy(g => g.Key.Pid);

    var any = false;
    foreach (var g in groups)
    {
        any = true;
        var names = string.Join(" | ", g.Select(x => x.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().Take(3));
        Console.WriteLine($"  VID {g.Key.Vid} PID {g.Key.Pid}  {Vendor(g.Key.Vid),-12} {names}");
    }
    if (!any) Console.WriteLine("  (none)");
}
catch (Exception ex)
{
    Console.WriteLine($"  ERROR: {ex.Message}");
}

// ---------------------------------------------------------------
// 5) Logitech HID++: talk directly to receivers and headsets
// ---------------------------------------------------------------
Console.WriteLine();
Console.WriteLine("=== 5) Logitech HID++ (direct battery read) ===");
LogitechProbe.Run();

Console.WriteLine();
Console.WriteLine("Done. Press Enter to close.");
Console.ReadLine();

// ---------------------------------------------------------------
async Task<string> ReadGattBattery(BluetoothLEDevice dev)
{
    var services = await dev
        .GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached)
        .AsTask().WaitAsync(timeout);

    if (services.Status != GattCommunicationStatus.Success)
        return $"connected, services unreadable ({services.Status})";
    if (services.Services.Count == 0)
        return "connected, no battery service";

    try
    {
        var chars = await services.Services[0]
            .GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached)
            .AsTask().WaitAsync(timeout);

        if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0)
            return $"connected, battery level not found ({chars.Status})";

        var read = await chars.Characteristics[0]
            .ReadValueAsync(BluetoothCacheMode.Uncached)
            .AsTask().WaitAsync(timeout);

        if (read.Status != GattCommunicationStatus.Success)
            return $"connected, read failed ({read.Status})";

        var level = DataReader.FromBuffer(read.Value).ReadByte();
        return $"{level,3}%  (GATT)";
    }
    finally
    {
        foreach (var s in services.Services) s.Dispose();
    }
}

static string Describe(BluetoothConnectionStatus s) =>
    s == BluetoothConnectionStatus.Connected ? "connected" : "not connected";

// Most common vendors of wireless mice, keyboards and headsets with a USB receiver.
static string Vendor(string vid) => vid switch
{
    "046D" => "Logitech",
    "1532" => "Razer",
    "1038" => "SteelSeries",
    "1B1C" => "Corsair",
    "0951" or "03F0" => "HyperX/HP",
    "1E7D" => "Roccat",
    "3434" => "Keychron",
    "258A" => "Sinowealth",
    "045E" => "Microsoft",
    "054C" => "Sony",
    "28DE" => "Valve",
    "0B05" => "Asus",
    _ => "",
};
