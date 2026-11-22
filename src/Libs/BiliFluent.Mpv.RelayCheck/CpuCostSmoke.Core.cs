// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    internal static async Task RunCoreAsync(Report report, Dictionary<string, string> options)
    {
        var settings = CoreSettings.Read(options);
        var state = new CoreState
        {
            StartedUtc = DateTimeOffset.UtcNow, DeadlineUtc = DateTimeOffset.UtcNow.AddSeconds(settings.MaxSeconds),
            DryRun = settings.DryRun, DataDirectory = Path.GetFileName(settings.Output), Session = ReadCoreSession(),
        };
        SaveCoreState(settings, state);
        if (!OperatingSystem.IsWindows() || (!settings.DryRun && !state.Session.Usable))
        {
            state.Status = "refused";
            state.Reason = state.Session.Reason;
            SaveCoreState(settings, state);
            report.Check("cpu-core: usable unlocked local desktop required; no lease acquired", false, state.Reason);
            return;
        }
        if (settings.PreflightOnly)
        {
            state.Status = "preflight-passed";
            SaveCoreState(settings, state);
            report.Check("cpu-core: local desktop preflight; no lease acquired", true);
            return;
        }
        if (Directory.Exists(settings.Output) && Directory.EnumerateFiles(settings.Output, "result.json", SearchOption.AllDirectories).Any())
            throw new InvalidOperationException("Core output already contains case data; use a new output directory.");

        Directory.CreateDirectory(settings.Output);
        state.Trials = settings.DryRun ? PlanEmptyCore() : PlanCore();
        WriteCoreManifests(settings, state.Trials);
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, args) => { args.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        var clock = Stopwatch.StartNew();
        try
        {
            for (var index = 0; index < state.Trials.Count; index++)
            {
                var trial = state.Trials[index];
                state.Current = trial.Key;
                state.Status = "waiting-for-lease";
                SaveCoreState(settings, state);
                if (RemainingCoreSeconds(settings, clock) <= ReserveCoreAnalysisSeconds(settings) || stop.IsCancellationRequested)
                {
                    state.Reason = stop.IsCancellationRequested ? "cancelled" : "overall-time-limit";
                    break;
                }
                state.Session = ReadCoreSession();
                if (!settings.DryRun && !state.Session.Usable)
                {
                    state.Reason = "desktop-became-unavailable: " + state.Session.Reason;
                    break;
                }
                await RunCoreTrialAsync(settings, state, trial, index, clock, stop.Token).ConfigureAwait(false);
                if (trial.Gate && trial.Status != "passed")
                {
                    state.Reason = "local-B-session-gate-failed: " + trial.Reason;
                    break;
                }
                if (!settings.DryRun && trial.EndOfBatch && index != state.Trials.Count - 1)
                {
                    state.Status = "yielding-between-batches";
                    SaveCoreState(settings, state);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Max(0, RemainingCoreSeconds(settings, clock) - ReserveCoreAnalysisSeconds(settings)))), stop.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { state.Reason = "cancelled"; }
        finally { Console.CancelKeyPress -= cancel; }
        foreach (var trial in state.Trials.Where(trial => trial.Status == "pending"))
        {
            trial.Status = "skipped";
            trial.Reason = state.Reason ?? "overall-time-limit";
        }
        state.Status = "analyzing";
        state.Current = null;
        SaveCoreState(settings, state);
        await AnalyzeCoreAsync(settings, state, Math.Max(1, RemainingCoreSeconds(settings, clock))).ConfigureAwait(false);
        state.EndedUtc = DateTimeOffset.UtcNow;
        state.ElapsedSeconds = clock.Elapsed.TotalSeconds;
        state.Status = state.Trials.All(trial => trial.Status == "passed") && state.AnalysisExit == 0 ? "finished" : "finished-with-failures";
        SaveCoreState(settings, state);
        report.Check("cpu-core: schedule and automatic analysis finished", state.Status == "finished", state.Reason);
    }

    private static List<CoreTrial> PlanCore()
    {
        var plan = new List<CoreTrial> { new("B", "cadence", 1) { Gate = true } };
        foreach (var sample in new[] { "A", "B", "C", "D", "E" })
            for (var pass = 1; pass <= 3; pass++) plan.Add(new(sample, "baseline", pass) { EndOfBatch = pass == 3 });
        AddCoreContrasts(plan, "D", ["copy", "software", "direct", "observe-off", "danmaku", "fast", "bilinear"], 3);
        for (var pass = 1; pass <= 3; pass++) plan.Add(new("E120", "baseline", pass) { EndOfBatch = pass == 3 });
        AddCoreContrasts(plan, "B", ["copy", "software", "direct", "observe-off", "danmaku", "node-off"], 2);
        return plan;
    }

    private static List<CoreTrial> PlanEmptyCore()
    {
        var plan = new List<CoreTrial>();
        AddCoreContrasts(plan, "A", ["direct"], 2, 1);
        return plan;
    }

    private static void AddCoreContrasts(List<CoreTrial> plan, string sample, string[] variants, int pairs, int baselineStart = 4)
    {
        var baseline = baselineStart;
        foreach (var variant in variants)
            for (var repetition = 1; repetition <= pairs; repetition++)
            {
                plan.Add(new(sample, "baseline", baseline++) { Comparison = sample + "-" + variant, Repetition = repetition, Arm = "baseline" });
                plan.Add(new(sample, variant, repetition) { Comparison = sample + "-" + variant, Repetition = repetition, Arm = "treatment", EndOfBatch = repetition == pairs });
            }
    }

    private static void WriteCoreManifests(CoreSettings settings, List<CoreTrial> plan)
    {
        foreach (var comparison in plan.Where(trial => trial.Comparison is not null).GroupBy(trial => trial.Comparison))
        {
            var lines = comparison.Select(trial => FormattableString.Invariant($"{trial.Comparison},{trial.Repetition},{trial.Arm},{trial.Key}"));
            File.WriteAllText(Path.Combine(settings.Output, "comparison-" + comparison.Key + ".csv"), "Comparison,Repetition,Arm,Key" + Environment.NewLine + string.Join(Environment.NewLine, lines) + Environment.NewLine);
        }
    }

    private static double RemainingCoreSeconds(CoreSettings settings, Stopwatch clock) => settings.MaxSeconds - clock.Elapsed.TotalSeconds;
    private static double ReserveCoreAnalysisSeconds(CoreSettings settings) => settings.DryRun ? 1 : 60;

    private static void SaveCoreState(CoreSettings settings, CoreState state)
    {
        state.UpdatedUtc = DateTimeOffset.UtcNow;
        state.ElapsedSeconds = (state.UpdatedUtc - state.StartedUtc).TotalSeconds;
        Directory.CreateDirectory(Path.GetDirectoryName(settings.StateFile)!);
        var temporary = settings.StateFile + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, settings.StateFile, true);
    }

    private sealed record CoreSettings(string Dll, string Media, string Output, string Lease, string StateFile, string Analysis,
        double MaxSeconds, bool DryRun, bool PreflightOnly, bool InjectEmptyFailure)
    {
        internal static CoreSettings Read(Dictionary<string, string> options)
        {
            var seconds = double.Parse(options.GetValueOrDefault("max-seconds", "5400"), CultureInfo.InvariantCulture);
            if (seconds is < 5 or > 5400) throw new InvalidOperationException("Core total time limit must be between 5 and 5400 seconds.");
            return new(options["dll"], options["media"], options["out"], options["lock"], options["state"], options["analysis"], seconds,
                options.GetValueOrDefault("dry-run") == "1", options.GetValueOrDefault("preflight-only") == "1", options.GetValueOrDefault("inject-empty-failure") == "1");
        }
    }

    private sealed class CoreTrial(string sample, string variant, int pass)
    {
        public string Sample { get; } = sample;
        public string Variant { get; } = variant;
        public int Pass { get; } = pass;
        public string Key => FormattableString.Invariant($"{Sample}-{Variant}-p{Pass}");
        public string? Comparison { get; init; }
        public int Repetition { get; init; }
        public string? Arm { get; init; }
        public bool Gate { get; init; }
        public bool EndOfBatch { get; init; }
        public string Status { get; set; } = "pending";
        public string? Reason { get; set; }
        public int? ExitCode { get; set; }
        public DateTimeOffset? StartedUtc { get; set; }
        public DateTimeOffset? EndedUtc { get; set; }
    }

    private sealed class CoreState
    {
        public DateTimeOffset StartedUtc { get; init; }
        public DateTimeOffset DeadlineUtc { get; init; }
        public DateTimeOffset? EndedUtc { get; set; }
        public DateTimeOffset UpdatedUtc { get; set; }
        public double ElapsedSeconds { get; set; }
        public bool DryRun { get; init; }
        public string DataDirectory { get; init; } = string.Empty;
        public string Status { get; set; } = "preflight";
        public string? Current { get; set; }
        public string? Reason { get; set; }
        public CoreSession Session { get; set; } = null!;
        public int? AnalysisExit { get; set; }
        public List<CoreTrial> Trials { get; set; } = [];
        public int Passed => Trials.Count(trial => trial.Status == "passed");
        public int Failed => Trials.Count(trial => trial.Status == "failed");
        public int Skipped => Trials.Count(trial => trial.Status == "skipped");
        public int Planned => Trials.Count;
    }
}
