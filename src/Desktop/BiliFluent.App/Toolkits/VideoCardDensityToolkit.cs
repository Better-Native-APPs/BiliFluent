using BiliCopilot.UI.Models.Constants;

namespace BiliCopilot.UI.Toolkits;

internal enum VideoCardDensity
{
    Compact = 0,
    Standard = 1,
    Large = 2,
}

internal static class VideoCardDensityToolkit
{
    internal static VideoCardDensity Read()
    {
        var saved = (VideoCardDensity)SettingsToolkit.ReadLocalSetting(SettingNames.VideoCardDensity, (int)VideoCardDensity.Standard);
        return IsSupported(saved) ? saved : VideoCardDensity.Standard;
    }

    internal static bool IsSupported(VideoCardDensity density)
        => density is VideoCardDensity.Compact or VideoCardDensity.Standard or VideoCardDensity.Large;

    internal static (double Width, double Height) GetDimensions(VideoCardDensity density)
        => density switch
        {
            VideoCardDensity.Compact => (184, 224),
            VideoCardDensity.Large => (240, 272),
            _ => (200, 240),
        };

    internal static void Apply(VideoCardDensity density)
    {
        var layout = (UniformGridLayout)Application.Current.Resources["VideoLayout"];
        (layout.MinItemWidth, layout.MinItemHeight) = GetDimensions(density);
    }
}
