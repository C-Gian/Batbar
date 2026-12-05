using System.Collections.Concurrent;

namespace Batbar.Core.Providers.Logitech;

/// <summary>
/// Steadies percentages computed from a voltage. A battery voltage wobbles a few mV between reads,
/// which made the headset jump 50% → 51% → 50%. Two rules:
/// 1) average the voltage over recent reads (exponential moving average);
/// 2) while discharging, the percentage never goes up (unless it jumps by a lot, e.g. battery swapped).
/// </summary>
internal sealed class VoltageSmoother
{
    private const double Alpha = 0.3;           // weight of the newest read
    private const int RiseAllowedWhenDischarging = 5;

    private readonly ConcurrentDictionary<string, (double Millivolts, int Percent, bool Charging)> _state = new();

    public (int Millivolts, int Percent) Smooth(string id, int millivolts, bool charging, Func<int, int> toPercent)
    {
        if (!_state.TryGetValue(id, out var previous) || previous.Charging != charging)
        {
            // First read, or plugged in / unplugged: start over from this value.
            var fresh = toPercent(millivolts);
            _state[id] = (millivolts, fresh, charging);
            return (millivolts, fresh);
        }

        var mv = previous.Millivolts + Alpha * (millivolts - previous.Millivolts);
        var percent = toPercent((int)Math.Round(mv));

        if (!charging && percent > previous.Percent && percent - previous.Percent < RiseAllowedWhenDischarging)
            percent = previous.Percent;

        _state[id] = (mv, percent, charging);
        return ((int)Math.Round(mv), percent);
    }

    public void Reset(string id) => _state.TryRemove(id, out _);
}
