using System.Text;
using HidSharp;

namespace Batbar.Probe;

/// <summary>
/// Talks HID++ (Logitech's own protocol) to Logitech USB receivers and headsets,
/// and prints the battery it manages to read.
/// </summary>
/// <remarks>
/// HID++ packets ("long" format, 20 bytes):
///   [0] 0x11 report id   [1] device index   [2] feature index   [3] (function &lt;&lt; 4) | software id   [4..] parameters
/// Device index: 1..6 = devices paired to a receiver, 0xFF = the device plugged in directly.
/// Feature index 0 is always "IRoot", which translates a feature id (e.g. 0x1004 battery) into its index.
/// References: Solaar (HID++ 2.0 features), HeadsetControl (G PRO headsets).
/// </remarks>
internal static class LogitechProbe
{
    private const int LogitechVid = 0x046D;
    private const byte LongReport = 0x11;
    private const int LongLength = 20;
    private const byte SoftwareId = 0x0A;
    private const int ReadTimeoutMs = 1000;

    private const ushort FeatureDeviceName = 0x0005;
    private const ushort FeatureBatteryStatus = 0x1000;
    private const ushort FeatureBatteryVoltage = 0x1001;
    private const ushort FeatureUnifiedBattery = 0x1004;

    // G PRO / PRO X / PRO X 2 headsets: fixed battery command, from HeadsetControl.
    private static readonly HashSet<int> GProHeadsets = new() { 0x0AA7, 0x0AAA, 0x0ABA, 0x0AFB, 0x0AFC };
    private const ushort GProHidppUsagePage = 0xFF43;
    private static readonly int[] GProPercent = { 100, 50, 30, 20, 5, 0 };
    private static readonly int[] GProVoltage = { 4150, 3830, 3780, 3740, 3670, 3320 };

    // Generic Li-ion curve, used only for devices that report a voltage (feature 0x1001).
    private static readonly int[] LiIonPercent = { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 0 };
    private static readonly int[] LiIonVoltage = { 4150, 4040, 3950, 3870, 3810, 3760, 3720, 3690, 3650, 3580, 3300 };

    public static void Run()
    {
        List<HidDevice> devices;
        try
        {
            // Only HID++ interfaces accept 20-byte output reports; mouse/keyboard interfaces are locked by Windows anyway.
            devices = DeviceList.Local.GetHidDevices(LogitechVid)
                .Where(d => SafeMaxOutput(d) == LongLength)
                .ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ERROR listing devices: {ex.Message}");
            return;
        }

        if (devices.Count == 0)
        {
            Console.WriteLine("  (no Logitech HID++ interface found)");
            return;
        }

        foreach (var dev in devices)
        {
            var page = UsagePage(dev);
            Console.WriteLine($"  [PID {dev.ProductID:X4}, usage page {(page is null ? "?" : page.Value.ToString("X4"))}] {SafeName(dev)}");

            if (GProHeadsets.Contains(dev.ProductID) && page is not null && page != GProHidppUsagePage)
            {
                Console.WriteLine("      skipped (not the headset's HID++ interface)");
                continue;
            }

            if (!dev.TryOpen(out HidStream stream))
            {
                Console.WriteLine("      cannot open this interface");
                continue;
            }

            using (stream)
            {
                stream.ReadTimeout = ReadTimeoutMs;
                var maxInput = Math.Max(SafeMaxInput(dev), LongLength);
                try
                {
                    if (GProHeadsets.Contains(dev.ProductID))
                        ProbeGProHeadset(stream, maxInput);
                    else
                        ProbeReceiver(stream, maxInput);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"      ERROR: {ex.Message}");
                }
            }
        }
    }

    // ---------------------------------------------------------------
    // G PRO headsets: feature index 0x06, function 0 → voltage (bytes 4-5), state (byte 6)
    // ---------------------------------------------------------------
    private static void ProbeGProHeadset(HidStream s, int maxInput)
    {
        var r = RequestWithSwId(s, maxInput, 0xFF, 0x06, 0, 0x0D);
        if (r.Error is not null)
        {
            Console.WriteLine($"      headset: {r.Error}");
            return;
        }

        var data = r.Data!;
        var voltage = (data[4] << 8) | data[5];
        var charging = data[6] == 0x03;
        if (voltage < GProVoltage[^1])
        {
            Console.WriteLine($"      headset: off or not reachable (raw voltage {voltage} mV)");
            return;
        }

        var percent = Interpolate(GProPercent, GProVoltage, voltage);
        Console.WriteLine($"      headset: {percent,3}%  ({voltage} mV{(charging ? ", charging" : "")})  [HID++ G PRO]");
    }

    // ---------------------------------------------------------------
    // Receivers (Lightspeed / Unifying / Bolt): HID++ 2.0 on device indexes 1..6
    // ---------------------------------------------------------------
    private static void ProbeReceiver(HidStream s, int maxInput)
    {
        var anyone = false;
        for (byte index = 1; index <= 6; index++)
        {
            // Ping (IRoot function 1): answers only if a HID++ 2.0 device is there and awake.
            var ping = Request(s, maxInput, index, 0x00, 1, 0x00, 0x00, 0x5A);
            if (ping.Error is not null) continue;

            anyone = true;
            var name = ReadName(s, maxInput, index) ?? "(name not available)";
            Console.WriteLine($"      device #{index}: {name}  (HID++ {ping.Data![4]}.{ping.Data[5]})");
            Console.WriteLine($"          battery: {ReadBattery(s, maxInput, index)}");
        }

        if (!anyone)
            Console.WriteLine("      no HID++ 2.0 device answered (is it on? move the mouse and retry)");
    }

    private static string ReadBattery(HidStream s, int maxInput, byte index)
    {
        var unified = FeatureIndex(s, maxInput, index, FeatureUnifiedBattery);
        if (unified is > 0)
        {
            var r = Request(s, maxInput, index, unified.Value, 1);   // get_status
            if (r.Error is not null) return $"0x1004 read failed ({r.Error})";
            return $"{r.Data![4],3}%  {UnifiedCharging(r.Data[6])}  [0x1004 unified battery]";
        }

        var status = FeatureIndex(s, maxInput, index, FeatureBatteryStatus);
        if (status is > 0)
        {
            var r = Request(s, maxInput, index, status.Value, 0);
            if (r.Error is not null) return $"0x1000 read failed ({r.Error})";
            return $"{r.Data![4],3}%  {StatusCharging(r.Data[6])}  [0x1000 battery status]";
        }

        var voltageFeature = FeatureIndex(s, maxInput, index, FeatureBatteryVoltage);
        if (voltageFeature is > 0)
        {
            var r = Request(s, maxInput, index, voltageFeature.Value, 0);
            if (r.Error is not null) return $"0x1001 read failed ({r.Error})";
            var mv = (r.Data![4] << 8) | r.Data[5];
            var charging = (r.Data[6] & 0x80) != 0;
            return $"~{Interpolate(LiIonPercent, LiIonVoltage, mv),3}%  ({mv} mV{(charging ? ", charging" : "")})  [0x1001 battery voltage]";
        }

        return "no known battery feature";
    }

    private static string? ReadName(HidStream s, int maxInput, byte index)
    {
        var fi = FeatureIndex(s, maxInput, index, FeatureDeviceName);
        if (fi is not > 0) return null;

        var count = Request(s, maxInput, index, fi.Value, 0);
        if (count.Error is not null) return null;

        var length = count.Data![4];
        var name = new StringBuilder();
        while (name.Length < length)
        {
            var part = Request(s, maxInput, index, fi.Value, 1, (byte)name.Length);
            if (part.Error is not null) break;
            var take = Math.Min(16, length - name.Length);
            var chunk = Encoding.ASCII.GetString(part.Data!, 4, take).TrimEnd('\0');
            if (chunk.Length == 0) break;
            name.Append(chunk);
        }
        return name.Length > 0 ? name.ToString() : null;
    }

    /// <summary>IRoot.getFeature: feature id → feature index (0 = not supported, null = no answer).</summary>
    private static byte? FeatureIndex(HidStream s, int maxInput, byte index, ushort featureId)
    {
        var r = Request(s, maxInput, index, 0x00, 0, (byte)(featureId >> 8), (byte)featureId);
        return r.Error is null ? r.Data![4] : null;
    }

    // ---------------------------------------------------------------
    // Low level: send one long report and wait for the matching answer
    // ---------------------------------------------------------------
    private readonly record struct Reply(byte[]? Data, string? Error);

    private static Reply Request(HidStream s, int maxInput, byte device, byte feature, int function,
                                 params byte[] args) =>
        RequestWithSwId(s, maxInput, device, feature, function, SoftwareId, args);

    private static Reply RequestWithSwId(HidStream s, int maxInput, byte device, byte feature, int function,
                                         byte swId, params byte[] args)
    {
        var request = new byte[LongLength];
        request[0] = LongReport;
        request[1] = device;
        request[2] = feature;
        request[3] = (byte)((function << 4) | (swId & 0x0F));
        Array.Copy(args, 0, request, 4, Math.Min(args.Length, LongLength - 4));
        s.Write(request);

        var buffer = new byte[maxInput];
        var deadline = DateTime.UtcNow.AddMilliseconds(ReadTimeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            int n;
            try { n = s.Read(buffer, 0, buffer.Length); }
            catch (TimeoutException) { break; }

            if (n < 7 || buffer[0] != LongReport || buffer[1] != device) continue;   // someone else's message

            // HID++ 2.0 error: [0x11, device, 0xFF, feature, function|swid, error code]
            if (buffer[2] == 0xFF && buffer[3] == feature && buffer[4] == request[3])
                return new Reply(null, $"device error 0x{buffer[5]:X2}");

            if (buffer[2] == feature && buffer[3] == request[3])
                return new Reply(buffer[..n], null);
        }
        return new Reply(null, "no answer");
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------
    private static int Interpolate(int[] percents, int[] voltages, int mv)
    {
        for (var i = 0; i < voltages.Length; i++)
        {
            if (mv >= voltages[i]) return percents[i];
            if (i < voltages.Length - 1 && mv >= voltages[i + 1])
            {
                var fraction = (double)(mv - voltages[i + 1]) / (voltages[i] - voltages[i + 1]);
                return percents[i + 1] + (int)(fraction * (percents[i] - percents[i + 1]));
            }
        }
        return 0;
    }

    private static string UnifiedCharging(byte b) => b switch
    {
        0 => "discharging",
        1 => "charging",
        2 => "charging (slow)",
        3 => "fully charged",
        _ => $"charging error ({b})",
    };

    private static string StatusCharging(byte b) => b switch
    {
        0 => "discharging",
        1 => "charging",
        2 => "almost full",
        3 => "fully charged",
        4 => "charging (slow)",
        _ => $"battery error ({b})",
    };

    private static ushort? UsagePage(HidDevice d)
    {
        try
        {
            var usage = d.GetReportDescriptor().DeviceItems
                .SelectMany(i => i.Usages.GetAllValues())
                .FirstOrDefault();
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

    private static int SafeMaxInput(HidDevice d)
    {
        try { return d.GetMaxInputReportLength(); } catch { return 0; }
    }

    private static string SafeName(HidDevice d)
    {
        try { return d.GetProductName(); } catch { return "(unknown)"; }
    }
}
