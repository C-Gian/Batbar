using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using Batbar.Core.Providers;
using HidSharp;

namespace Batbar.Core.Monitoring;

/// <summary>
/// Runs all providers in the background, periodically and whenever a USB/HID device is plugged
/// or unplugged, and publishes the merged list of devices.
/// One provider failing or hanging never affects the others.
/// </summary>
public sealed class BatteryMonitor : IDisposable
{
    private static readonly TimeSpan ProviderTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan DeviceChangeDebounce = TimeSpan.FromSeconds(2);

    private readonly IReadOnlyList<IBatteryProvider> _providers;
    private readonly Dictionary<IBatteryProvider, IReadOnlyList<DeviceBattery>> _lastByProvider = new();
    private readonly Dictionary<IBatteryProvider, Task> _running = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private Timer? _pollTimer;
    private Timer? _debounceTimer;

    public BatteryMonitor(IEnumerable<IBatteryProvider> providers, TimeSpan interval)
    {
        _providers = providers.ToList();
        Interval = interval;
    }

    /// <summary>How often all devices are read.</summary>
    public TimeSpan Interval { get; }

    /// <summary>Latest merged list of devices.</summary>
    public IReadOnlyList<DeviceBattery> Devices { get; private set; } = Array.Empty<DeviceBattery>();

    /// <summary>Raised (on a background thread) after every refresh.</summary>
    public event EventHandler<IReadOnlyList<DeviceBattery>>? Updated;

    public void Start()
    {
        DeviceList.Local.Changed += OnDeviceListChanged;
        _pollTimer = new Timer(_ => _ = RefreshAsync(), null, TimeSpan.Zero, Interval);
        Log.Info($"Monitor started: {string.Join(", ", _providers.Select(p => p.Name))}, every {Interval.TotalSeconds:0}s");
    }

    /// <summary>Reads all providers now. Concurrent calls are merged into one.</summary>
    public async Task RefreshAsync()
    {
        if (_cts.IsCancellationRequested) return;
        if (!await _refreshGate.WaitAsync(0)) return; // a refresh is already running

        try
        {
            await Task.WhenAll(_providers.Select(RunProviderAsync));

            List<DeviceBattery> merged;
            lock (_lock)
            {
                merged = _lastByProvider.Values.SelectMany(v => v)
                    .GroupBy(d => d.Id).Select(g => g.First())
                    .OrderBy(d => d.Kind).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }

            Devices = merged;
            try
            {
                Updated?.Invoke(this, merged);
            }
            catch (Exception ex)
            {
                Log.Error("Monitor: Updated handler failed", ex);
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RunProviderAsync(IBatteryProvider provider)
    {
        // If the previous read of this provider is still stuck, don't pile up another one.
        lock (_lock)
        {
            if (_running.TryGetValue(provider, out var previous) && !previous.IsCompleted)
            {
                Log.Warn($"Monitor: {provider.Name} still busy, skipping this round");
                return;
            }
        }

        var task = Task.Run(() => provider.ReadAll(_cts.Token), _cts.Token);
        lock (_lock) _running[provider] = task;

        try
        {
            var devices = await task.WaitAsync(ProviderTimeout, _cts.Token);
            lock (_lock) _lastByProvider[provider] = devices;
        }
        catch (TimeoutException)
        {
            Log.Warn($"Monitor: {provider.Name} timed out after {ProviderTimeout.TotalSeconds:0}s, keeping last data");
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
        catch (Exception ex)
        {
            Log.Error($"Monitor: {provider.Name} failed, keeping last data", ex);
        }
    }

    private void OnDeviceListChanged(object? sender, DeviceListChangedEventArgs e)
    {
        // Plug/unplug events come in bursts: wait a moment, then refresh once.
        lock (_lock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = new Timer(_ => _ = RefreshAsync(), null, DeviceChangeDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        DeviceList.Local.Changed -= OnDeviceListChanged;
        _cts.Cancel();
        _pollTimer?.Dispose();
        lock (_lock) _debounceTimer?.Dispose();
        foreach (var p in _providers)
        {
            try { p.Dispose(); } catch { /* ignore */ }
        }
    }
}
