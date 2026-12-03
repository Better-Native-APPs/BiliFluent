namespace BiliCopilot.UI.Resolvers;

internal static class PlayerVolumePolicy
{
    internal const double DefaultVolume = 100d;

    internal static double GetMaximum(double maximum)
        => double.IsFinite(maximum) && maximum > 0 ? maximum : DefaultVolume;

    internal static double Clamp(double volume, double maximum)
        => Math.Clamp(double.IsFinite(volume) ? volume : DefaultVolume, 0, GetMaximum(maximum));
}
