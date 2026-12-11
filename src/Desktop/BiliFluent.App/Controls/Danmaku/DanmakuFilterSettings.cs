// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.ViewModels.Components;

namespace BiliCopilot.UI.Controls.Danmaku;

internal static class DanmakuFilterSettings
{
    internal static DanmakuFilterStore Store { get; } = CreateStore();

    private static DanmakuFilterStore CreateStore()
    {
        var account = GlobalDependencies.Services.GetRequiredService<AccountViewModel>();
        var folder = Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalFolder.Path;
        var store = new DanmakuFilterStore(Path.Combine(folder, nameof(SettingNames.DanmakuFilterRules) + ".json"), account.AccountId);
        account.AccountChanged += (_, _) => store.UseAccount(account.AccountId);
        return store;
    }
}
