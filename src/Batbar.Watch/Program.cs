// batbar phase 1a: live view of the battery engine.
// R = refresh now, Q = quit. Plug/unplug a receiver or turn a device on/off to test hot-plug.
using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using Batbar.Core.Monitoring;
using Batbar.Core.Providers;
using Batbar.Core.Providers.Bluetooth;
using Batbar.Core.Providers.Logitech;

Console.OutputEncoding = System.Text.Encoding.UTF8;

var providers = new IBatteryProvider[] { new LogitechProvider(), new BluetoothProvider() };
using var monitor = new BatteryMonitor(providers, TimeSpan.FromSeconds(30));
var consoleLock = new object();

monitor.Updated += (_, devices) =>
{
    lock (consoleLock) Print(devices);
};

Console.WriteLine("Starting... (first read can take a few seconds)");
monitor.Start();

while (true)
{
    var key = Console.ReadKey(intercept: true).Key;
    if (key == ConsoleKey.Q) break;
    if (key == ConsoleKey.R)
    {
        lock (consoleLock) Console.WriteLine("Refreshing...");
        _ = monitor.RefreshAsync();
    }
}

void Print(IReadOnlyList<DeviceBattery> devices)
{
    Console.WriteLine();
    Console.WriteLine($"--- {DateTime.Now:HH:mm:ss} --- {devices.Count} device(s)   [R] refresh  [Q] quit   log: {Log.FilePath}");
    if (devices.Count == 0)
    {
        Console.WriteLine("  (no devices)");
        return;
    }

    foreach (var d in devices)
    {
        var percent = d.Percent is null ? "  ?" : $"{d.Percent,3}";
        var state = !d.Connected ? "disconnected" : d.Charging switch
        {
            ChargingState.Charging => "charging",
            ChargingState.Full => "full",
            _ => "",
        };

        var previous = Console.ForegroundColor;
        Console.ForegroundColor = !d.Connected || d.Percent is null ? ConsoleColor.DarkGray
            : d.Percent > 50 ? ConsoleColor.Green
            : d.Percent > 20 ? ConsoleColor.Yellow
            : ConsoleColor.Red;
        Console.WriteLine($"  {d.Kind,-10} {d.Name,-40} {percent}%  {state,-12} [{d.Provider}: {d.Detail}]");
        Console.ForegroundColor = previous;
    }
}
