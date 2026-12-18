using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Services;

public static class FadeMath
{
    public static float Interpolate(float from, float to, double progress01, FadeCurve curve)
    {
        var t = Math.Clamp(progress01, 0.0, 1.0);
        var eased = curve switch
        {
            FadeCurve.Linear => t,
            FadeCurve.EaseInOut => t < 0.5
                ? 2.0 * t * t
                : 1.0 - Math.Pow(-2.0 * t + 2.0, 2.0) / 2.0,
            _ => t
        };

        return (float)(from + (to - from) * eased);
    }

    public static float ComputeTargetVolume(float originalVolume, DuckLevelMode mode, int duckLevelPercent)
    {
        var ratio = Math.Clamp(duckLevelPercent, 0, 100) / 100f;
        var target = mode switch
        {
            DuckLevelMode.AbsolutePercentage => Math.Min(originalVolume, ratio),
            DuckLevelMode.ProportionalToCurrent => originalVolume * ratio,
            _ => Math.Min(originalVolume, ratio)
        };
        return Math.Clamp(target, 0f, 1f);
    }
}
