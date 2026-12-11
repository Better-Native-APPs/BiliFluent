// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Microsoft.UI.Xaml.Data;

namespace BiliCopilot.UI.Converters;

/// <summary>
/// 偏好画质的可读文本转换器.
/// </summary>
internal sealed partial class PreferQualityTypeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is PreferQualityType quality
            ? ResourceToolkit.GetLocalizedString(quality switch
            {
                PreferQualityType.UHD8K => StringNames.PreferredQuality8K,
                PreferQualityType.DolbyVision => StringNames.PreferredQualityDolbyVision,
                PreferQualityType.HDR => StringNames.PreferredQualityHDR,
                PreferQualityType.UHD => StringNames.PreferredQuality4K,
                PreferQualityType.HD1080P60 => StringNames.PreferredQuality1080P60,
                PreferQualityType.HD1080PPlus => StringNames.PreferredQuality1080PPlus,
                PreferQualityType.HD => StringNames.PreferredQuality1080P,
                PreferQualityType.HD720P60 => StringNames.PreferredQuality720P60,
                PreferQualityType.HD720P => StringNames.PreferredQuality720P,
                PreferQualityType.SD480P => StringNames.PreferredQuality480P,
                PreferQualityType.SD360P => StringNames.PreferredQuality360P,
                PreferQualityType.SD240P => StringNames.PreferredQuality240P,
                _ => StringNames.QualityAuto,
            })
            : string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
}
