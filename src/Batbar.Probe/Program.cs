// Fase 0 di batbar: elenca i dispositivi e prova a leggerne la batteria in 3 modi.
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// Proprietà in cui Windows scrive la batteria che conosce già
// (è lo stesso numero che vedi in Impostazioni > Bluetooth e altri dispositivi).
const string BatteryProperty = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
var timeout = TimeSpan.FromSeconds(8);

// ---------------------------------------------------------------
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
