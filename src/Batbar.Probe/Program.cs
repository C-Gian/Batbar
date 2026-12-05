// Fase 0 di batbar: elenca i dispositivi e prova a leggerne la batteria in 3 modi.
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using System.Text.RegularExpressions;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Storage.Streams;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// Proprietà in cui Windows scrive la batteria che conosce già
// (è lo stesso numero che vedi in Impostazioni > Bluetooth e altri dispositivi).
const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
var timeout = TimeSpan.FromSeconds(8);

// ---------------------------------------------------------------
// 0) C'è una radio Bluetooth ed è accesa?
Console.WriteLine("=== 0) Radio Bluetooth del PC ===");
try
{
    var radios = await Radio.GetRadiosAsync().AsTask().WaitAsync(timeout);
    var bt = radios.Where(r => r.Kind == RadioKind.Bluetooth).ToList();
    if (bt.Count == 0) Console.WriteLine("  (nessuna radio Bluetooth trovata)");
    foreach (var r in bt) Console.WriteLine($"  {r.Name,-40} {(r.State == RadioState.On ? "accesa" : r.State.ToString())}");
}
catch (Exception ex)
{
    Console.WriteLine($"  ERRORE: {ex.Message}");
}
Console.WriteLine();

// 1) Batteria "pubblicata" da Windows sui dispositivi PnP
// ---------------------------------------------------------------
Console.WriteLine("=== 1) Batteria nota a Windows (proprietà del dispositivo) ===");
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
    if (found == 0) Console.WriteLine("  (nessun dispositivo con batteria pubblicata)");
}
catch (Exception ex)
{
    Console.WriteLine($"  ERRORE: {ex.Message}");
}

// ---------------------------------------------------------------
// 2) Dispositivi Bluetooth classici associati
// ---------------------------------------------------------------
Console.WriteLine();
Console.WriteLine("=== 2) Bluetooth classico associati ===");
try
{
    var classic = await DeviceInformation
        .FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true))
        .AsTask().WaitAsync(timeout);

    if (classic.Count == 0) Console.WriteLine("  (nessuno)");
    foreach (var d in classic)
    {
        try
        {
            using var dev = await BluetoothDevice.FromIdAsync(d.Id).AsTask().WaitAsync(timeout);
            var stato = dev is null ? "non accessibile" : Stato(dev.ConnectionStatus);
            Console.WriteLine($"  {d.Name,-40} {stato}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  {d.Name,-40} ERRORE: {ex.Message}");
        }
    }
}
catch (Exception ex)
{
    Console.WriteLine($"  ERRORE: {ex.Message}");
}

// ---------------------------------------------------------------
// 3) Bluetooth Low Energy associati: chiedo la batteria al dispositivo (GATT 0x180F)
// ---------------------------------------------------------------
Console.WriteLine();
Console.WriteLine("=== 3) Bluetooth LE associati (lettura diretta GATT) ===");
try
{
    var le = await DeviceInformation
        .FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true))
        .AsTask().WaitAsync(timeout);

    if (le.Count == 0) Console.WriteLine("  (nessuno)");
    foreach (var d in le)
    {
        try
        {
            using var dev = await BluetoothLEDevice.FromIdAsync(d.Id).AsTask().WaitAsync(timeout);
            if (dev is null)
            {
                Console.WriteLine($"  {d.Name,-40} non accessibile");
                continue;
            }
            if (dev.ConnectionStatus != BluetoothConnectionStatus.Connected)
            {
                Console.WriteLine($"  {d.Name,-40} {Stato(dev.ConnectionStatus)}");
                continue;
            }
            Console.WriteLine($"  {d.Name,-40} {await LeggiBatteriaGatt(dev)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  {d.Name,-40} ERRORE: {ex.Message}");
        }
    }
}
catch (Exception ex)
{
    Console.WriteLine($"  ERRORE: {ex.Message}");
}

// 4) Dispositivi USB di input (HID): qui compaiono i ricevitori USB proprietari
Console.WriteLine();
Console.WriteLine("=== 4) Dispositivi USB di input (HID), raggruppati per produttore/modello ===");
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
        Console.WriteLine($"  VID {g.Key.Vid} PID {g.Key.Pid}  {Marca(g.Key.Vid),-12} {names}");
    }
    if (!any) Console.WriteLine("  (nessuno)");
}
catch (Exception ex)
{
    Console.WriteLine($"  ERRORE: {ex.Message}");
}

Console.WriteLine();
Console.WriteLine("Fatto. Premi Invio per chiudere.");
Console.ReadLine();

// ---------------------------------------------------------------
async Task<string> LeggiBatteriaGatt(BluetoothLEDevice dev)
{
    var services = await dev
        .GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached)
        .AsTask().WaitAsync(timeout);

    if (services.Status != GattCommunicationStatus.Success)
        return $"connesso, servizi non leggibili ({services.Status})";
    if (services.Services.Count == 0)
        return "connesso, nessun servizio batteria";

    try
    {
        var chars = await services.Services[0]
            .GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached)
            .AsTask().WaitAsync(timeout);

        if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0)
            return $"connesso, livello batteria non trovato ({chars.Status})";

        var read = await chars.Characteristics[0]
            .ReadValueAsync(BluetoothCacheMode.Uncached)
            .AsTask().WaitAsync(timeout);

        if (read.Status != GattCommunicationStatus.Success)
            return $"connesso, lettura fallita ({read.Status})";

        var level = DataReader.FromBuffer(read.Value).ReadByte();
        return $"{level,3}%  (GATT)";
    }
    finally
    {
        foreach (var s in services.Services) s.Dispose();
    }
}

static string Stato(BluetoothConnectionStatus s) =>
    s == BluetoothConnectionStatus.Connected ? "connesso" : "non connesso";

// Produttori più comuni di mouse, tastiere e cuffie wireless con ricevitore USB.
static string Marca(string vid) => vid switch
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
