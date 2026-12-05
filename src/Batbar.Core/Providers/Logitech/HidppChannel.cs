using HidSharp;

namespace Batbar.Core.Providers.Logitech;

/// <summary>
/// One open HID++ interface ("long" reports, 20 bytes). Sends a request and waits for the matching reply.
/// </summary>
/// <remarks>
/// Packet: [0] 0x11  [1] device index  [2] feature index  [3] (function &lt;&lt; 4) | software id  [4..19] parameters.
/// Device index 1..6 = device paired to a receiver, 0xFF = device plugged in directly (or the receiver itself).
/// Other programs (G HUB, ...) may share the interface: their traffic is ignored by matching
/// device index, feature index, function and software id.
/// </remarks>
internal sealed class HidppChannel : IDisposable
{
    public const int LongLength = 20;
    private const byte LongReport = 0x11;
    private const byte DefaultSoftwareId = 0x0A;

    private readonly HidStream _stream;
    private readonly byte[] _buffer;

    private HidppChannel(HidStream stream, int maxInput)
    {
        _stream = stream;
        _buffer = new byte[Math.Max(maxInput, LongLength)];
    }

    public static HidppChannel? TryOpen(HidDevice device)
    {
        try
        {
            if (!device.TryOpen(out HidStream stream)) return null;
            return new HidppChannel(stream, device.GetMaxInputReportLength());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Sends a request and returns the reply parameters (bytes 4..), or null on error/timeout.</summary>
    public byte[]? Request(byte device, byte feature, int function, int timeoutMs, params byte[] args) =>
        RequestWithSoftwareId(device, feature, function, DefaultSoftwareId, timeoutMs, args);

    public byte[]? RequestWithSoftwareId(byte device, byte feature, int function, byte softwareId, int timeoutMs, params byte[] args)
    {
        var request = new byte[LongLength];
        request[0] = LongReport;
        request[1] = device;
        request[2] = feature;
        request[3] = (byte)(((function & 0x0F) << 4) | (softwareId & 0x0F));
        Array.Copy(args, 0, request, 4, Math.Min(args.Length, LongLength - 4));

        try
        {
            _stream.Write(request);
        }
        catch (Exception)
        {
            return null;
        }

        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            var remaining = deadline - Environment.TickCount64;
            if (remaining <= 0) return null;
            _stream.ReadTimeout = (int)remaining;

            int n;
            try
            {
                n = _stream.Read(_buffer, 0, _buffer.Length);
            }
            catch (TimeoutException)
            {
                return null;
            }
            catch (IOException)
            {
                return null; // device unplugged while reading
            }

            if (n < 7 || _buffer[0] != LongReport || _buffer[1] != device) continue;

            // HID++ 2.0 error: [0x11, device, 0xFF, feature, function|swid, error code]
            if (_buffer[2] == 0xFF && _buffer[3] == feature && _buffer[4] == request[3]) return null;

            if (_buffer[2] == feature && _buffer[3] == request[3])
                return _buffer[4..n];
        }
    }

    public void Dispose() => _stream.Dispose();
}
