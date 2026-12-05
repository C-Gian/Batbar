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
    private static readonly TimeSpan DeviceChangeDebounce = TimeSpan.FromSeconds(1);

    /// <summary>How often the cheap "quick read" runs (devices turned on/off show up this fast).</summary>
    public static readonly TimeSpan QuickInterval = TimeSpan.FromSeconds(3);

    private readonly IReadOnlyList<IBatteryProvider> _providers;
    private readonly Dictionary<IBatteryProvider, IReadOnlyList<DeviceBattery>> _lastByProvider = new();
    private readonly Dictionary<IBatteryProvider, Task> _running = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private Timer? _pollTimer;
    private Timer? _quickTimer;
    private DateTime _startedAt;
    private int _quickTicks;

    /// <summary>Right after Windows starts, devices and USB receivers can take a while to be ready.</summary>
    private static readonly TimeSpan WarmUp = TimeSpan.FromMinutes(3);
    private Timer? _debounceTimer;

    public BatteryMonitor(IEnumerable<IBatteryProvider> providers, TimeSpan interval)
    {
        _providers = providers.ToList();
        Interval = interval;
    }

    /// <summary>How often all devices are read.</summary>
    public TimeSpan Interval { get; private set; }

    public void SetInterval(TimeSpan interval)
    {
        if (interval == Interval) return;
        Interval = interval;
        _pollTimer?.Change(interval, interval);
        Log.Info($"Monitor: full refresh every {interval.TotalSeconds:0}s");
    }

    /// <summary>Latest merged list of devices.</summary>
    public IReadOnlyList<DeviceBattery> Devices { get; private set; } = Array.Empty<DeviceBattery>();

    /// <summary>Raised (on a background thread) after every refresh.</summary>
    public event EventHandler<IReadOnlyList<DeviceBattery>>? Updated;

    public void Start()
    {
        DeviceList.Local.Changed += OnDeviceListChanged;
        _pollTimer = new Timer(_ => _ = RefreshAsync(), null, TimeSpan.Zero, Interval);
        _startedAt = DateTime.UtcNow;
        _quickTimer = new Timer(_ => OnQuickTick(), null, QuickInterval, QuickInterval);
        Log.Info($"Monitor started: {string.Join(", ", _providers.Select(p => p.Name))}, every {Interval.TotalSeconds:0}s");
    }

    /// <summary>
    /// Reads all providers now (quick = only the cheap checks). Concurrent calls are merged into one.
    /// Results are published as soon as each provider answers: a slow provider never delays the others.
    /// </summary>
    public Task RefreshAsync(bool quick = false) => RefreshAsync(quick, fromTimer: false);

    private async Task RefreshAsync(bool quick, bool fromTimer)
    {
        if (_cts.IsCancellationRequested) return;
        if (quick || fromTimer)
        {
            if (!await _refreshGate.WaitAsync(0)) return; // something is already running: skip this quick round
        }
        else
        {
            try { await _refreshGate.WaitAsync(_cts.Token); } // a full read always happens, after the current one
            catch (OperationCanceledException) { return; }
        }

        try
        {
            await Task.WhenAll(_providers.Select(p => RunProviderAsync(p, quick)));
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>
    /// Every 3 s. Normally a cheap quick read; but while no device is readable (e.g. just after boot,
    /// when receivers are still waking up) a full read, so devices show up as soon as they answer:
    /// every 3 s during the first minutes, then every 15 s.
    /// </summary>
    private void OnQuickTick()
    {
        _quickTicks++;
        var anyReadable = Devices.Any(d => d.Connected && d.Percent is not null);
        if (anyReadable)
        {
            _ = RefreshAsync(quick: true);
            return;
        }

        var warmingUp = DateTime.UtcNow - _startedAt < WarmUp;
        if (warmingUp || _quickTicks % 5 == 0) _ = RefreshAsync(quick: false, fromTimer: true);
        else _ = RefreshAsync(quick: true);
    }

    private void Publish()
    {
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

    private async Task RunProviderAsync(IBatteryProvider provider, bool quick)
    {
        // If the previous read of this provider is still stuck, don't pile up another one.
        lock (_lock)
        {
            if (_running.TryGetValue(provider, out var previous) && !previous.IsCompleted)
            {
                if (!quick) Log.Warn($"Monitor: {provider.Name} still busy, skipping this round");
                return;
            }
        }

        var task = Task.Run(() => quick ? provider.QuickRead(_cts.Token) : provider.ReadAll(_cts.Token), _cts.Token);
        lock (_lock) _running[provider] = task;

        try
        {
            var devices = await task.WaitAsync(ProviderTimeout, _cts.Token);
            if (devices is null) return; // no quick check for this provider: keep its last full result
            lock (_lock) _lastByProvider[provider] = devices;
            Publish();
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
        _quickTimer?.Dispose();
        lock (_lock) _debounceTimer?.Dispose();
        foreach (var p in _providers)
        {
            try { p.Dispose(); } catch { /* ignore */ }
        }
    }
}
