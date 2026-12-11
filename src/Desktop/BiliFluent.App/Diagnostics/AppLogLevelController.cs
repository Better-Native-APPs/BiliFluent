// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models.Constants;
using BiliCopilot.UI.Platform.Settings;
using BiliCopilot.UI.Services;
using Serilog.Core;
using Serilog.Events;

namespace BiliCopilot.UI.Diagnostics;

internal static class AppLogLevelController
{
#if DEBUG
    internal const AppLogLevel DefaultLevel = AppLogLevel.Debug;
#else
    internal const AppLogLevel DefaultLevel = AppLogLevel.Error;
#endif

    public static LoggingLevelSwitch LevelSwitch { get; } = new(ToSerilogLevel(DefaultLevel));

    public static string GetEffectiveLogDirectory()
    {
        try
        {
            if (Microsoft.Windows.Storage.ApplicationData.GetDefault().TemporaryFolder?.Path is { Length: > 0 } path)
            {
                var directory = Path.Combine(path, "Logger");
                Directory.CreateDirectory(directory);
                return directory;
            }
        }
        catch (Exception ex) when (ManagedTemporaryCache.IsAccessFailure(ex)) { }

        var cacheDirectory = Path.Combine(Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalCacheFolder.Path, "Logger");
        Directory.CreateDirectory(cacheDirectory);
        return cacheDirectory;
    }

    public static void Apply(AppLogLevel level, bool diagnosticOverrideActive)
    {
        var minimum = ToSerilogLevel(level);
        LevelSwitch.MinimumLevel = diagnosticOverrideActive && minimum > LogEventLevel.Information
            ? LogEventLevel.Information : minimum;
    }

    internal static void RefreshFromSettings()
    {
        // Also usable before DI initialization and in the headless background process.
        var settings = new LocalSettingsToolkit();
        Apply(GetSelectedLevel(),
            settings.ReadLocalSetting(SettingNames.PlaybackStutterDiagnosticsEnabled.ToString(), false)
            || settings.ReadLocalSetting(SettingNames.PerformanceSamplingEnabled.ToString(), false));
    }

    internal static AppLogLevel GetSelectedLevel()
    {
        var settings = new LocalSettingsToolkit();
        // Do not persist the build default: only an explicit user selection follows across builds.
        return settings.IsSettingKeyExist(SettingNames.AppLogLevel.ToString())
            ? settings.ReadLocalSetting(SettingNames.AppLogLevel.ToString(), DefaultLevel) : DefaultLevel;
    }

    private static LogEventLevel ToSerilogLevel(AppLogLevel level) => level switch
    {
        // Debug includes trace/verbose events: the debug build records everything.
        AppLogLevel.Debug => LogEventLevel.Verbose,
        AppLogLevel.Information => LogEventLevel.Information,
        AppLogLevel.Warning => LogEventLevel.Warning,
        _ => LogEventLevel.Error,
    };
}
