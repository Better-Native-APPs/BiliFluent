// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Toolkits;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.Storage;
using Richasy.BiliKernel;
using Richasy.BiliKernel.Bili.Authorization;
using Richasy.BiliKernel.Bili.Moment;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.Background;
using Windows.System.Power;

namespace BiliCopilot.UI.Services.Notifications;

/// <summary>
/// Out-of-process COM background task that checks followed video moments when the main app is closed.
/// Cooperates with Windows Battery Saver, BackgroundWorkCost, and system network conditions.
/// </summary>
[Guid("C7A4D8B2-6F31-4E5A-9C12-8D4B7A2E91F0")]
public sealed class VideoMomentBackgroundTask : IBackgroundTask
{
    public const string ClsidString = "C7A4D8B2-6F31-4E5A-9C12-8D4B7A2E91F0";
    public static readonly Guid Clsid = new(ClsidString);

    private const long MaxLogBytes = 512 * 1024;
    private static readonly TimeSpan TaskRunTimeout = TimeSpan.FromSeconds(22);

    public static string PrimaryUiMutexName => $"Local\\BiliFluent.PrimaryUi.{AppChannelIdentity.InstanceKey}";

    public void Run(IBackgroundTaskInstance taskInstance)
    {
        var deferral = taskInstance.GetDeferral();
        var stopwatch = Stopwatch.StartNew();
        var cts = new CancellationTokenSource(TaskRunTimeout);

        void OnCanceled(IBackgroundTaskInstance sender, BackgroundTaskCancellationReason reason)
        {
            WriteLog($"canceled reason={reason}");
            try
            {
                cts.Cancel();
            }
            catch
            {
                // Cancellation source may already be disposed.
            }
        }

        taskInstance.Canceled += OnCanceled;
        _ = RunCoreAsync(taskInstance, deferral, stopwatch, cts, OnCanceled);
    }

    private static async Task RunCoreAsync(
        IBackgroundTaskInstance taskInstance,
        BackgroundTaskDeferral deferral,
        Stopwatch stopwatch,
        CancellationTokenSource cts,
        BackgroundTaskCanceledEventHandler onCanceled)
    {
        var registeredAppNotifications = false;
        try
        {
            using (cts)
            {
                var isForegroundRunning = IsPrimaryUiRunning();
                var isEnergySaverOn = ReadEnergySaverOn();
                var isWorkCostHigh = ReadBackgroundWorkCostHigh();

                var preAuthContext = new BackgroundRunContext(
                    IsNotificationEnabled: NotificationLocalSettings.ReadIsNotificationEnabled(),
                    IsVideoMomentNotificationEnabled: NotificationLocalSettings.ReadIsVideoMomentNotificationEnabled(),
                    IsBackgroundNotificationEnabled: NotificationLocalSettings.ReadIsBackgroundNotificationEnabled(),
                    PauseOnBatterySaver: NotificationLocalSettings.ReadPauseOnBatterySaver(),
                    IsForegroundRunning: isForegroundRunning,
                    IsSignedIn: true,
                    IsEnergySaverOn: isEnergySaverOn,
                    IsBackgroundWorkCostHigh: isWorkCostHigh);

                var preDecision = VideoMomentNotificationPolicy.EvaluateBackgroundRun(preAuthContext);
                if (!preDecision.ShouldRun)
                {
                    WriteLog($"run result=skip reason={preDecision.Reason} battery-saver={isEnergySaverOn} cost-high={isWorkCostHigh} ms={stopwatch.ElapsedMilliseconds}");
                    return;
                }

                await using var services = BuildHeadlessServices();
                var tokenResolver = services.GetRequiredService<IBiliTokenResolver>();
                var token = tokenResolver.GetToken();
                var isSignedIn = token is not null && token.UserId > 0;
                if (!isSignedIn)
                {
                    WriteLog($"run result=skip reason=signed-out ms={stopwatch.ElapsedMilliseconds}");
                    return;
                }

                var momentService = services.GetRequiredService<IMomentDiscoveryService>();
                var outcome = await VideoMomentNotificationEngine.CheckAndNotifyAsync(
                    momentService,
                    ensureManagerRegistered: true,
                    cts.Token).ConfigureAwait(false);

                registeredAppNotifications = outcome.NotifiedCount > 0;
                WriteLog($"run result={(outcome.Completed ? "ok" : "incomplete")} reason={outcome.Reason} notified={outcome.NotifiedCount} seen={outcome.SeenCount} seed={outcome.WasColdSeed} ms={stopwatch.ElapsedMilliseconds}");
            }
        }
        catch (OperationCanceledException)
        {
            WriteLog($"run result=canceled ms={stopwatch.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            WriteLog($"run result=error type={ex.GetType().Name} ms={stopwatch.ElapsedMilliseconds}");
        }
        finally
        {
            taskInstance.Canceled -= onCanceled;
            if (registeredAppNotifications)
            {
                try
                {
                    AppNotificationManager.Default.Unregister();
                }
                catch
                {
                    // Ignore teardown errors on process exit.
                }
            }

            deferral.Complete();
            BackgroundTaskComServer.SignalCompleted();
        }
    }

    private static ServiceProvider BuildHeadlessServices()
        => new ServiceCollection()
            .AddBiliClient()
            .AddBiliAuthenticator()
            .AddWinUICookiesResolver()
            .AddWinUITokenResolver()
            .AddMomentDiscoveryService()
            .BuildServiceProvider();

    private static bool IsPrimaryUiRunning()
    {
        try
        {
            if (Mutex.TryOpenExisting(PrimaryUiMutexName, out var existing))
            {
                existing.Dispose();
                return true;
            }
        }
        catch
        {
            // Treat inability to open mutex as foreground not running.
        }

        return false;
    }

    private static bool ReadEnergySaverOn()
    {
        try
        {
            return PowerManager.EnergySaverStatus == EnergySaverStatus.On;
        }
        catch
        {
            return false;
        }
    }

    private static bool ReadBackgroundWorkCostHigh()
    {
        try
        {
            return BackgroundWorkCost.CurrentBackgroundWorkCost == BackgroundWorkCostValue.High;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteLog(string message)
    {
        try
        {
            var loggerDir = Path.Combine(ApplicationData.GetDefault().LocalFolder.Path, "Logger");
            Directory.CreateDirectory(loggerDir);
            var logPath = Path.Combine(loggerDir, "bg-notify.log");
            if (File.Exists(logPath) && new FileInfo(logPath).Length > MaxLogBytes)
            {
                File.WriteAllText(logPath, string.Empty);
            }

            var line = string.Create(
                CultureInfo.InvariantCulture,
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [INF] BgNotify | {message}{Environment.NewLine}");
            File.AppendAllText(logPath, line);
        }
        catch
        {
            // Never fail a background task because of logging I/O.
        }
    }
}
