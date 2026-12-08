// Copyright (c) BiliFluent. All rights reserved.

using Microsoft.Windows.Storage;
using Richasy.WinUIKernel.Share.Toolkits;

namespace BiliCopilot.UI.Platform.Settings;

internal sealed class LocalSettingsToolkit : SharedSettingsToolkit
{
    private ApplicationDataContainer? _settingContainer;

    protected override ApplicationDataContainer GetSettingContainer()
        => _settingContainer ??= ApplicationData.GetDefault().LocalSettings.CreateContainer("v1", ApplicationDataCreateDisposition.Always);
}
