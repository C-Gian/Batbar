namespace Batbar.Core.Providers.Logitech;

/// <summary>Voltage (mV) → percentage, for devices that only report a voltage.</summary>
internal static class BatteryCurves
{
    /// <summary>G PRO / PRO X / PRO X 2 headsets (from HeadsetControl).</summary>
    public static readonly (int[] Percent, int[] Millivolts) GPro =
        (new[] { 100, 50, 30, 20, 5, 0 }, new[] { 4150, 3830, 3780, 3740, 3670, 3320 });

    /// <summary>Generic single-cell Li-ion curve.</summary>
    public static readonly (int[] Percent, int[] Millivolts) LiIon =
        (new[] { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 0 },
         new[] { 4150, 4040, 3950, 3870, 3810, 3760, 3720, 3690, 3650, 3580, 3300 });

    /// <summary>Linear interpolation on a descending curve.</summary>
    public static int ToPercent((int[] Percent, int[] Millivolts) curve, int mv)
    {
        var (p, v) = curve;
        for (var i = 0; i < v.Length; i++)
        {
            if (mv >= v[i]) return p[i];
            if (i < v.Length - 1 && mv >= v[i + 1])
            {
                var fraction = (double)(mv - v[i + 1]) / (v[i] - v[i + 1]);
                return p[i + 1] + (int)Math.Round(fraction * (p[i] - p[i + 1]));
            }
        }
        return 0;
    }
}
