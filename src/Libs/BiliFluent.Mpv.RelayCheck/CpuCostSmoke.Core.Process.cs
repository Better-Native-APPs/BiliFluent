// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private static readonly string[] CorePhaseNames = ["fill", "steady"];
    private static async Task RunCoreTrialAsync(CoreSettings settings, CoreState state, CoreTrial trial, int index,
        Stopwatch clock, CancellationToken stop)
    {
        var ownsLease = false;
        try
        {
            while (!CoreCreateDirectoryW(settings.Lease, 0))
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 183) throw new InvalidOperationException("Smoke lease creation failed with Win32 status " + error.ToString(CultureInfo.InvariantCulture));
                if (RemainingCoreSeconds(settings, clock) <= ReserveCoreAnalysisSeconds(settings)) throw new TimeoutException();
                if (!settings.DryRun && !ReadCoreSession().Usable) throw new InvalidOperationException("Desktop unavailable while waiting for the smoke lease.");
                SaveCoreState(settings, state);
                await Task.Delay(1000, stop).ConfigureAwait(false);
            }
            ownsLease = true;
            File.WriteAllText(Path.Combine(settings.Lease, "owner"), FormattableString.Invariant($"cpucost {trial.Key} {DateTimeOffset.UtcNow:O}"));
            if (!settings.DryRun && !ReadCoreSession().Usable) throw new InvalidOperationException("Desktop unavailable after acquiring the smoke lease.");
            trial.StartedUtc = DateTimeOffset.UtcNow;
            trial.Status = "running";
            state.Status = "running";
            SaveCoreState(settings, state);
            var emptyMode = settings.InjectEmptyFailure && index == 0 ? "__core_empty_failure__" : "unit";
            var arguments = settings.DryRun ? new[] { emptyMode } : new[] { "cpu-cost-smoke", "dll=" + settings.Dll,
                "media=" + settings.Media, "out=" + settings.Output, "lock=" + settings.Lease,
                "sample=" + trial.Sample, "variant=" + trial.Variant, "pass=" + trial.Pass.ToString(CultureInfo.InvariantCulture) };
            var limit = Math.Min(120, Math.Max(1, RemainingCoreSeconds(settings, clock) - ReserveCoreAnalysisSeconds(settings)));
            var result = await RunCoreProcessAsync(Environment.ProcessPath!, [typeof(CpuCostSmoke).Assembly.Location, .. arguments], limit,
                !settings.DryRun, stop, () => SaveCoreState(settings, state)).ConfigureAwait(false);
            File.WriteAllText(Path.Combine(settings.Output, trial.Key + ".log"), result.Output);
            trial.ExitCode = result.Exit;
            if (settings.DryRun) WriteEmptyCoreResult(settings, trial, settings.InjectEmptyFailure && index == 0);
            trial.Reason = result.Reason ?? CheckCoreResult(settings, trial);
            trial.Status = trial.Reason is null ? "passed" : "failed";
        }
        catch (OperationCanceledException) { trial.Status = "failed"; trial.Reason = "cancelled"; throw; }
        catch (Exception ex)
        {
            trial.Status = "failed";
            trial.Reason = ex is InvalidOperationException ? ex.Message : ex.GetType().Name;
        }
        finally
        {
            trial.EndedUtc = DateTimeOffset.UtcNow;
            if (ownsLease)
            {
                File.Delete(Path.Combine(settings.Lease, "owner"));
                Directory.Delete(settings.Lease);
            }
            SaveCoreState(settings, state);
        }
    }

    private static async Task<CoreProcessResult> RunCoreProcessAsync(string executable, string[] arguments, double seconds,
        bool guardDesktop, CancellationToken stop, Action? heartbeat = null)
    {
        using var process = new Process { StartInfo = new(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) return new(-1, string.Empty, "child-process-did-not-start");
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var exited = process.WaitForExitAsync(CancellationToken.None);
        var clock = Stopwatch.StartNew();
        string? failure = null;
        try
        {
            while (!exited.IsCompleted)
            {
                if (stop.IsCancellationRequested) { failure = "cancelled"; break; }
                if (clock.Elapsed.TotalSeconds >= seconds) { failure = "child-process-time-limit"; break; }
                if (guardDesktop && !ReadCoreSession().Usable) { failure = "desktop-became-unavailable-during-pass"; break; }
                await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(Math.Min(1, Math.Max(0, seconds - clock.Elapsed.TotalSeconds))), stop)).ConfigureAwait(false);
                heartbeat?.Invoke();
            }
        }
        finally
        {
            if (!exited.IsCompleted)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            await exited.ConfigureAwait(false);
        }
        var text = await output.ConfigureAwait(false) + await error.ConfigureAwait(false);
        return new(process.ExitCode, text, failure);
    }

    private static string? CheckCoreResult(CoreSettings settings, CoreTrial trial)
    {
        var file = Path.Combine(settings.Output, trial.Key, "result.json");
        if (!File.Exists(file)) return "case-result-missing";
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var row = document.RootElement;
        if (trial.ExitCode != 0) return "child-process-exit-" + trial.ExitCode?.ToString(CultureInfo.InvariantCulture);
        if (row.GetProperty("Status").GetString() != "complete")
            return row.TryGetProperty("Failure", out var failure) && failure.ValueKind == JsonValueKind.String ? failure.GetString() : "case-not-complete";
        if (settings.DryRun) return null;
        if (row.GetProperty("SteadyInterrupted").GetBoolean()) return "playback-interrupted";
        if (row.GetProperty("Environment").GetProperty("remote-desktop-session").GetString() != "no") return "not-a-local-desktop-result";
        if (trial.Gate && (!double.TryParse(row.GetProperty("Environment").GetProperty("display-fps").GetString(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var display) || !double.IsFinite(display) || display < 60)) return "local-B-display-refresh-gate-failed";
        foreach (var phase in row.GetProperty("Phases").EnumerateArray())
        {
            if (!phase.GetProperty("Comparable").GetBoolean()) return "playback-comparability-gate-failed";
            if (trial.Gate)
                foreach (var counter in new[] { "FrameDrop", "VoDelayed", "DecoderDrop" })
                    if (!phase.GetProperty("Drops").GetProperty(counter).TryGetInt64(out var value) || value > 3) return "local-B-drop-gate-failed";
        }
        return null;
    }

    private static async Task AnalyzeCoreAsync(CoreSettings settings, CoreState state, double seconds)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var powershell = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
        var arguments = new List<string> { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", settings.Analysis,
            "-Data", settings.Output, "-Out", settings.Output };
        if (settings.DryRun) arguments.Add("-AllowDryRun");
        try
        {
            var result = await RunCoreProcessAsync(powershell, [.. arguments], seconds, false, CancellationToken.None).ConfigureAwait(false);
            state.AnalysisExit = result.Exit;
            File.WriteAllText(Path.Combine(settings.Output, "analysis.log"), result.Output.Replace(settings.Analysis, "<analysis-script>", StringComparison.Ordinal));
            state.Reason ??= result.Reason ?? (result.Exit == 0 ? null : "analysis-exit-" + result.Exit.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex) { state.AnalysisExit = -1; state.Reason ??= "analysis-" + ex.GetType().Name; }
    }

    private static void WriteEmptyCoreResult(CoreSettings settings, CoreTrial trial, bool fail)
    {
        var groups = new Dictionary<string, double> { ["mpv-demux"] = 0, ["mpv-core"] = 0,
            ["mpv-video-decode"] = 0, ["mpv-curl"] = 0, ["managed-threadpool"] = 0 };
        var phases = CorePhaseNames.Select(name => new
        {
            Name = name, ProcessMsPerSecond = 0, Groups = groups, Comparable = true, ThreadSumGapPercent = 0, GcPauseMs = 0,
            Drops = new { FrameDrop = 0, VoDelayed = 0, DecoderDrop = 0 }, Gpu = new { Engines = new Dictionary<string, object>() },
        });
        var row = new
        {
            trial.Key, trial.Sample, trial.Variant, trial.Pass, Status = fail ? "halted" : "complete",
            Failure = fail ? "injected-empty-pass-failure" : null, Exclusive = true, SteadyInterrupted = false, DryRun = true,
            DataKind = "EMPTY TEST ONLY: no media, no rendering, no CPU measurement", Phases = phases,
            Environment = new Dictionary<string, string> { ["remote-desktop-session"] = "empty-test", ["display-fps"] = "not-measured", ["measurement-revision"] = "empty-test" },
        };
        var directory = Path.Combine(settings.Output, trial.Key);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(row, JsonOptions));
    }

    private sealed record CoreProcessResult(int Exit, string Output, string? Reason);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CoreCreateDirectoryW(string path, nint security);
}
