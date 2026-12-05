using System.Collections.Concurrent;
using System.Text;
using Batbar.Core.Diagnostics;
using Batbar.Core.Models;
using HidSharp;

namespace Batbar.Core.Providers.Logitech;

/// <summary>
/// Logitech devices over HID++: every receiver (Lightspeed, Unifying, Bolt) and HID++ 2.0 device,
/// discovered at runtime (IRoot), plus small quirks for headsets that need a fixed command.
/// </summary>
public sealed class LogitechProvider : IBatteryProvider
{
    private const int LogitechVid = 0x046D;
    private const int PingTimeoutMs = 400;
    private const int RequestTimeoutMs = 800;

    private const ushort FeatureDeviceName = 0x0005;
    private const ushort FeatureBatteryStatus = 0x1000;
    private const ushort FeatureBatteryVoltage = 0x1001;
    private const ushort FeatureUnifiedBattery = 0x1004;
    private const ushort FeatureAdcMeasurement = 0x1F20;

    // Headsets that answer a fixed "voltage" command on usage page 0xFF43 (from HeadsetControl).
    private static readonly HashSet<int> GProHeadsets = new() { 0x0AA7, 0x0AAA, 0x0ABA, 0x0AFB, 0x0AFC };
    private const ushort GProUsagePage = 0xFF43;

    // What we learned about each device slot, so we don't rediscover it on every poll.
    private readonly ConcurrentDictionary<string, SlotInfo> _slots = new();

    // Steadies percentages derived from a voltage (headsets, 0x1001, 0x1F20).
    private static readonly VoltageSmoother Smoother = new();

    private sealed record SlotInfo(string Name, DeviceKind Kind, ushort BatteryFeature, byte BatteryIndex);

    // Wireless mice/keyboards go to sleep when idle and stop answering: keep showing the last
    // reading for a while instead of flashing "disconnected" every time the mouse rests.
    private static readonly TimeSpan SleepGrace = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<string, (DeviceBattery Reading, DateTime At)> _lastGood = new();

    // Latest entry per receiver slot, used by quick reads.
    private readonly ConcurrentDictionary<string, DeviceBattery> _lastEntry = new();

    public string Name => "Logitech HID++";

    public IReadOnlyList<DeviceBattery> ReadAll(CancellationToken cancellationToken) => Read(quick: false, cancellationToken);

    /// <summary>
    /// Quick mode: headsets are re-read (one small request each), receiver slots are pinged only
    /// for devices we know but that are currently off; everything else comes from the cache.
    /// </summary>
    public IReadOnlyList<DeviceBattery>? QuickRead(CancellationToken cancellationToken) => Read(quick: true, cancellationToken);

    private IReadOnlyList<DeviceBattery> Read(bool quick, CancellationToken cancellationToken)
    {
        var result = new List<DeviceBattery>();

        List<HidDevice> interfaces;
        try
        {
            // Only HID++ interfaces accept 20-byte output reports.
            interfaces = DeviceList.Local.GetHidDevices(LogitechVid)
                .Where(d => SafeMaxOutput(d) == HidppChannel.LongLength)
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Error("Logitech: cannot list HID devices", ex);
            return result;
        }

        foreach (var hid in interfaces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var page = UsagePage(hid);
                var isGPro = GProHeadsets.Contains(hid.ProductID);
                if (isGPro && page is not null && page != GProUsagePage) continue;

                using var channel = HidppChannel.TryOpen(hid);
                if (channel is null)
                {
                    Log.Warn($"Logitech: cannot open {hid.ProductID:X4} ({hid.DevicePath})");
                    continue;
                }

                if (isGPro)
                    result.Add(ReadGProHeadset(channel, hid));
                else
                    result.AddRange(ReadHidpp20(channel, hid, quick, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Error($"Logitech: error on {hid.ProductID:X4}", ex);
            }
        }

        // The same physical device can appear on more than one interface: keep the best entry per id.
        return result
            .GroupBy(d => d.Id)
            .Select(g => g.OrderByDescending(d => d.Connected).ThenByDescending(d => d.Percent.HasValue).First())
            .ToList();
    }

    // ---------------------------------------------------------------
    // G PRO headsets: feature index 0x06, function 0 → voltage (bytes 0-1), state (byte 2)
    // ---------------------------------------------------------------
    private static DeviceBattery ReadGProHeadset(HidppChannel channel, HidDevice hid)
    {
        var name = SafeProductName(hid) ?? "Logitech headset";
        var id = $"logitech:{hid.ProductID:X4}:headset";

        var reply = channel.RequestWithSoftwareId(0xFF, 0x06, 0, 0x0D, RequestTimeoutMs);
        if (reply is null)
        {
            Smoother.Reset(id);
            return new DeviceBattery(id, name, DeviceKind.Headset, null, ChargingState.Unknown, false, "Logitech HID++", "no answer (headset off?)");
        }

        var raw = (reply[0] << 8) | reply[1];
        if (raw < BatteryCurves.GPro.Millivolts[^1])
        {
            Smoother.Reset(id);
            return new DeviceBattery(id, name, DeviceKind.Headset, null, ChargingState.Unknown, false, "Logitech HID++", $"{raw} mV (headset off?)");
        }

        var isCharging = reply[2] == 0x03;
        var (mv, percent) = Smoother.Smooth(id, raw, isCharging, v => BatteryCurves.ToPercent(BatteryCurves.GPro, v));
        return new DeviceBattery(id, name, DeviceKind.Headset, percent,
            isCharging ? ChargingState.Charging : ChargingState.Discharging, true, "Logitech HID++", $"G PRO voltage {mv} mV (raw {raw})");
    }

    // ---------------------------------------------------------------
    // HID++ 2.0: receiver slots 1..6, or 0xFF for a device plugged in directly
    // ---------------------------------------------------------------
    private IEnumerable<DeviceBattery> ReadHidpp20(HidppChannel channel, HidDevice hid, bool quick, CancellationToken ct)
    {
        var found = new List<DeviceBattery>();
        var isReceiver = (SafeProductName(hid) ?? "").Contains("Receiver", StringComparison.OrdinalIgnoreCase);
        var indexes = isReceiver ? new byte[] { 1, 2, 3, 4, 5, 6 } : new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 };

        foreach (var index in indexes)
        {
            ct.ThrowIfCancellationRequested();
            var slotKey = $"{hid.ProductID:X4}:{index}";

            if (quick)
            {
                // Unknown slot: only full reads look for new devices.
                if (!_lastEntry.TryGetValue(slotKey, out var cachedEntry)) continue;
                // Known and on: reuse the last reading, the next full read refreshes it.
                if (cachedEntry.Connected)
                {
                    found.Add(cachedEntry);
                    continue;
                }
                // Known but off: ping it, to notice quickly when it is turned on.
            }

            var entry = ReadSlot(channel, hid, index, slotKey);
            if (entry is null)
            {
                _lastEntry.TryRemove(slotKey, out _);
                continue;
            }
            _lastEntry[slotKey] = entry;
            found.Add(entry);
        }

        return found;
    }

    private DeviceBattery? ReadSlot(HidppChannel channel, HidDevice hid, byte index, string slotKey)
    {
        // Ping (IRoot function 1): only an awake HID++ 2.0 device answers.
        var ping = channel.Request(index, 0x00, 1, PingTimeoutMs, 0x00, 0x00, 0x5A);
        if (ping is null)
        {
            if (_lastGood.TryGetValue(slotKey, out var last) && DateTime.UtcNow - last.At < SleepGrace)
            {
                // Probably just asleep: keep the last reading.
                return last.Reading with { Detail = $"asleep, last reading {last.At.ToLocalTime():HH:mm}" };
            }

            // A device we knew is now off / out of range: report it as disconnected.
            return _slots.TryGetValue(slotKey, out var known)
                ? new DeviceBattery(Id(hid, index, known.Name), known.Name, known.Kind, null, ChargingState.Unknown, false, Name, "not answering")
                : null;
        }

        var slot = _slots.TryGetValue(slotKey, out var cached) ? cached : Discover(channel, index);
        if (slot is null) return null;
        _slots[slotKey] = slot;

        var battery = ReadBattery(channel, index, slot, slotKey);
        if (battery is null)
        {
            // Feature indexes may have changed (e.g. firmware update): rediscover next time.
            _slots.TryRemove(slotKey, out _);
        }

        var entry = new DeviceBattery(Id(hid, index, slot.Name), slot.Name, slot.Kind,
            battery?.Percent, battery?.Charging ?? ChargingState.Unknown, true, Name,
            battery?.Detail ?? "battery not readable");
        if (entry.Percent is not null) _lastGood[slotKey] = (entry, DateTime.UtcNow);
        return entry;
    }

    private static SlotInfo? Discover(HidppChannel channel, byte index)
    {
        var (name, kind) = ReadNameAndKind(channel, index);

        foreach (var feature in new[] { FeatureUnifiedBattery, FeatureBatteryStatus, FeatureBatteryVoltage, FeatureAdcMeasurement })
        {
            var fi = FeatureIndex(channel, index, feature);
            if (fi is > 0) return new SlotInfo(name, kind, feature, fi.Value);
        }

        // Device answers but exposes no battery feature we know: still show it with "?".
        return new SlotInfo(name, kind, 0, 0);
    }

    private sealed record BatteryReading(int? Percent, ChargingState Charging, string Detail);

    private static BatteryReading? ReadBattery(HidppChannel channel, byte index, SlotInfo slot, string key)
    {
        switch (slot.BatteryFeature)
        {
            case 0:
                return new BatteryReading(null, ChargingState.Unknown, "no known battery feature");

            case FeatureUnifiedBattery:
            {
                var r = channel.Request(index, slot.BatteryIndex, 1, RequestTimeoutMs); // get_status
                if (r is null) return null;
                // [0] state of charge %, [1] level flags (8 full, 4 good, 2 low, 1 critical), [2] charging status
                int? percent = r[0] > 0 ? r[0] : LevelToPercent(r[1]);
                return new BatteryReading(percent, r[2] switch
                {
                    0 => ChargingState.Discharging,
                    1 or 2 => ChargingState.Charging,
                    3 => ChargingState.Full,
                    _ => ChargingState.Unknown,
                }, "HID++ 0x1004");
            }

            case FeatureBatteryStatus:
            {
                var r = channel.Request(index, slot.BatteryIndex, 0, RequestTimeoutMs);
                if (r is null) return null;
                // [0] level %, [1] next level, [2] status
                return new BatteryReading(r[0], r[2] switch
                {
                    0 => ChargingState.Discharging,
                    1 or 2 or 4 => ChargingState.Charging,
                    3 => ChargingState.Full,
                    _ => ChargingState.Unknown,
                }, "HID++ 0x1000");
            }

            case FeatureBatteryVoltage:
            {
                var r = channel.Request(index, slot.BatteryIndex, 0, RequestTimeoutMs);
                if (r is null) return null;
                var mv = (r[0] << 8) | r[1];
                var isCharging = (r[2] & 0x80) != 0;
                var (avg, percent) = Smoother.Smooth(key, mv, isCharging, v => BatteryCurves.ToPercent(BatteryCurves.LiIon, v));
                return new BatteryReading(percent, isCharging ? ChargingState.Charging : ChargingState.Discharging, $"HID++ 0x1001 {avg} mV");
            }

            case FeatureAdcMeasurement:
            {
                var r = channel.Request(index, slot.BatteryIndex, 0, RequestTimeoutMs);
                if (r is null) return null;
                var mv = (r[0] << 8) | r[1];
                if (mv == 0) return new BatteryReading(null, ChargingState.Unknown, "HID++ 0x1F20 no reading");
                var isCharging = r[2] == 0x03;
                var (avg, percent) = Smoother.Smooth(key, mv, isCharging, v => BatteryCurves.ToPercent(BatteryCurves.GPro, v));
                return new BatteryReading(percent, isCharging ? ChargingState.Charging : ChargingState.Discharging, $"HID++ 0x1F20 {avg} mV");
            }

            default:
                return null;
        }
    }

    private static (string Name, DeviceKind Kind) ReadNameAndKind(HidppChannel channel, byte index)
    {
        var fi = FeatureIndex(channel, index, FeatureDeviceName);
        if (fi is not > 0) return ($"Logitech device #{index}", DeviceKind.Unknown);

        var name = new StringBuilder();
        var count = channel.Request(index, fi.Value, 0, RequestTimeoutMs);
        if (count is not null)
        {
            var length = count[0];
            while (name.Length < length)
            {
                var part = channel.Request(index, fi.Value, 1, RequestTimeoutMs, (byte)name.Length);
                if (part is null) break;
                var chunk = Encoding.ASCII.GetString(part, 0, Math.Min(16, length - name.Length)).TrimEnd('\0');
                if (chunk.Length == 0) break;
                name.Append(chunk);
            }
        }

        // Function 2: device type. 0 keyboard, 2 numpad, 3 mouse, 4 touchpad, 5 trackball.
        var type = channel.Request(index, fi.Value, 2, RequestTimeoutMs);
        var kind = type?[0] switch
        {
            0 or 2 => DeviceKind.Keyboard,
            3 or 4 or 5 => DeviceKind.Mouse,
            _ => GuessKind(name.ToString()),
        };

        return (name.Length > 0 ? name.ToString() : $"Logitech device #{index}", kind);
    }

    /// <summary>IRoot.getFeature: feature id → index (0 = not supported, null = no answer).</summary>
    private static byte? FeatureIndex(HidppChannel channel, byte index, ushort featureId)
    {
        var r = channel.Request(index, 0x00, 0, RequestTimeoutMs, (byte)(featureId >> 8), (byte)featureId);
        return r?[0];
    }

    private static int? LevelToPercent(byte flags) =>
        (flags & 0x08) != 0 ? 100 :
        (flags & 0x04) != 0 ? 60 :
        (flags & 0x02) != 0 ? 20 :
        (flags & 0x01) != 0 ? 5 : null;

    internal static DeviceKind GuessKind(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("mouse") || n.Contains("mx master") || n.Contains("g305") || n.Contains("g502") || n.Contains("superlight")) return DeviceKind.Mouse;
        if (n.Contains("keyboard") || n.Contains("keys") || n.Contains("tkl")) return DeviceKind.Keyboard;
        if (n.Contains("headset") || n.Contains("headphone")) return DeviceKind.Headset;
        return DeviceKind.Unknown;
    }

    private static string Id(HidDevice hid, byte index, string name) => $"logitech:{hid.ProductID:X4}:{index}:{name}";

    private static ushort? UsagePage(HidDevice d)
    {
        try
        {
            var usage = d.GetReportDescriptor().DeviceItems.SelectMany(i => i.Usages.GetAllValues()).FirstOrDefault();
            return usage == 0 ? null : (ushort)(usage >> 16);
        }
        catch
        {
            return null;
        }
    }

    private static int SafeMaxOutput(HidDevice d)
    {
        try { return d.GetMaxOutputReportLength(); } catch { return 0; }
    }

    private static string? SafeProductName(HidDevice d)
    {
        try { return d.GetProductName(); } catch { return null; }
    }

    public void Dispose()
    {
    }
}
