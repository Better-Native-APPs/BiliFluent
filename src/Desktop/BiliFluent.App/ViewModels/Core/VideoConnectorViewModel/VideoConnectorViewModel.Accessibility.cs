// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Controls.Player;
using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Toolkits;
using Richasy.BiliKernel.Models.Media;

namespace BiliCopilot.UI.ViewModels.Core;

public sealed partial class VideoConnectorViewModel
{
    /// <summary>Current video identifier and partition, without adding visual elements.</summary>
    public string AccessibleDetailsHelpText
    {
        get
        {
            var information = _view?.Information;
            var snapshot = _snapshot?.Video;
            var bvid = VideoAccessibilityFormatter.GetBvid(
                string.IsNullOrWhiteSpace(information?.BvId) ? snapshot?.BvId : information.BvId,
                information?.Identifier.Id ?? snapshot?.Identifier.Id);
            var partition = information?.GetExtensionIfNotNull<string>(VideoExtensionDataId.TagName);
            if (string.IsNullOrWhiteSpace(partition))
            {
                partition = snapshot?.GetExtensionIfNotNull<string>(VideoExtensionDataId.TagName);
            }
            return VideoAccessibilityFormatter.FormatDetails(
                bvid,
                partition,
                ResourceToolkit.GetLocalizedString(StringNames.VideoBvidFormat),
                ResourceToolkit.GetLocalizedString(StringNames.VideoPartitionFormat));
        }
    }

    /// <summary>Metadata available to assistive technology in the details group.</summary>
    public string AccessibleDetailsItemStatus => AccessibleDetailsHelpText;
}
