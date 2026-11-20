// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private sealed class GpuEngineSampler : IDisposable
    {
        private readonly long _origin;
        private readonly CaseResult _row;
        private readonly ManualResetEventSlim _ready = new(false);
        private readonly ManualResetEvent _stop = new(false);
        private readonly Thread _thread;
        private readonly List<GpuPoint> _samples = [];
        private readonly object _gate = new();

        internal GpuEngineSampler(long origin, CaseResult row)
        {
            _origin = origin;
            _row = row;
            CounterPath = FormattableString.Invariant($"\\GPU Engine(pid_{Environment.ProcessId}_*)\\Utilization Percentage");
            _thread = new Thread(Run) { IsBackground = true, Name = "cpu-cost-gpu-counters" };
            _thread.Start();
            _ready.Wait();
        }

        internal string CounterPath { get; }

        internal List<GpuPoint> Copy()
        {
            lock (_gate) return [.. _samples];
        }

        private void Run()
        {
            nint query = 0;
            nint counter = 0;
            uint setupStatus = 0;
            try
            {
                setupStatus = PdhOpenQueryW(null, 0, out query);
                if (setupStatus == 0) setupStatus = PdhAddEnglishCounterW(query, CounterPath, 0, out counter);
                if (setupStatus == 0) _ = PdhCollectQueryData(query); // First sample establishes the timer baseline.
                _ready.Set();
                var next = Stopwatch.GetElapsedTime(_origin).TotalSeconds + 1;
                while (!_stop.WaitOne(TimeSpan.FromSeconds(Math.Max(0, next - Stopwatch.GetElapsedTime(_origin).TotalSeconds))))
                {
                    if (query != 0 && counter == 0) setupStatus = PdhAddEnglishCounterW(query, CounterPath, 0, out counter);
                    var status = setupStatus == 0 ? PdhCollectQueryData(query) : setupStatus;
                    var point = status == 0 ? Read(counter) : Empty(Hex(status));
                    lock (_gate) _samples.Add(point);
                    next += 1;
                    if (next < Stopwatch.GetElapsedTime(_origin).TotalSeconds) next = Stopwatch.GetElapsedTime(_origin).TotalSeconds + 1;
                }
            }
            catch (Exception ex)
            {
                lock (_gate) _samples.Add(Empty(ex.GetType().Name));
            }
            finally
            {
                _ready.Set();
                if (query != 0) _ = PdhCloseQuery(query);
            }
        }

        private GpuPoint Read(nint counter)
        {
            uint bytes = 0;
            uint count = 0;
            var status = PdhGetFormattedCounterArrayW(counter, 0x8200, ref bytes, ref count, 0); // DOUBLE | NOCAP100.
            if (status != 0x800007D2 || bytes == 0) return Empty(Hex(status)); // PDH_MORE_DATA is the size-query result.
            var buffer = Marshal.AllocHGlobal(checked((int)bytes));
            try
            {
                status = PdhGetFormattedCounterArrayW(counter, 0x8200, ref bytes, ref count, buffer);
                if (status != 0) return Empty(Hex(status));
                var engines = new Dictionary<string, double>(StringComparer.Ordinal);
                var instances = new List<GpuInstance>();
                var size = Marshal.SizeOf<PdhCounterItem>();
                for (var index = 0; index < count; index++)
                {
                    var item = Marshal.PtrToStructure<PdhCounterItem>(buffer + checked(index * size));
                    var name = Marshal.PtrToStringUni(item.Name) ?? string.Empty;
                    var value = item.Value.Status is 0 or 1 && double.IsFinite(item.Value.Value) ? item.Value.Value : (double?)null;
                    instances.Add(new(name, Hex(item.Value.Status), value));
                    var marker = name.IndexOf("_engtype_", StringComparison.Ordinal);
                    if (marker >= 0 && value is { } valid)
                    {
                        var engine = name[(marker + 9)..];
                        engines[engine] = engines.GetValueOrDefault(engine) + valid;
                    }
                }

                return new(Stopwatch.GetElapsedTime(_origin).TotalSeconds, Hex(status), engines, instances);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private GpuPoint Empty(string status) => new(Stopwatch.GetElapsedTime(_origin).TotalSeconds, status, [], []);

        public void Dispose()
        {
            _stop.Set();
            _thread.Join();
            CaptureGpu(this, _row); // Retain samples even if playback or cache validation stopped the pass.
            _ready.Dispose();
            _stop.Dispose();
        }
    }

    private static GpuPhase MeasureGpu(List<GpuPoint> samples, double start, double end)
    {
        var selected = samples.Where(point => point.WallSeconds > start && point.WallSeconds <= end).ToArray();
        var engines = new Dictionary<string, GpuPercentiles>(StringComparer.Ordinal);
        foreach (var engine in selected.SelectMany(point => point.Engines.Keys).Distinct().Order(StringComparer.Ordinal))
        {
            var values = selected.Where(point => point.Engines.ContainsKey(engine)).Select(point => point.Engines[engine]).Order().ToArray();
            var middle = values.Length / 2;
            var median = values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
            engines.Add(engine, new(values.Length, median, values[Math.Max(0, (int)Math.Ceiling(values.Length * 0.95) - 1)]));
        }

        return new(selected.Length, selected.Count(point => point.Engines.Count > 0), engines,
            engines.Count == 0, engines.Count > 0 && selected.SelectMany(point => point.Engines.Values).All(value => value == 0),
            selected.Select(point => point.Status).Distinct().ToList());
    }

    private static string Hex(uint value) => "0x" + value.ToString("X8", CultureInfo.InvariantCulture);

    private sealed record GpuInstance(string Name, string Status, double? Percentage);
    private sealed record GpuPoint(double WallSeconds, string Status, Dictionary<string, double> Engines, List<GpuInstance> Instances);
    private sealed record GpuPercentiles(int Samples, double Median, double P95);
    private sealed record GpuPhase(int Samples, int ValidSamples, Dictionary<string, GpuPercentiles> Engines,
        bool Unavailable, bool AllZero, List<string> CounterStatuses);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PdhCounterValue
    {
        public readonly uint Status;
        public readonly double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PdhCounterItem
    {
        public readonly nint Name;
        public readonly PdhCounterValue Value;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? source, nuint userData, out nint query);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nuint userData, out nint counter);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(nint query);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bytes, ref uint count, nint items);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(nint query);
}
