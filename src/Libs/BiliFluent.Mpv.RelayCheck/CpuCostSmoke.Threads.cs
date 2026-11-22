// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private sealed class ThreadRoles
    {
        private readonly ConcurrentDictionary<uint, int> _roles = new();
        internal ThreadRoles()
        {
            RelayLogger = new RoleLogger(this, 1);
            EventLogger = new RoleLogger(this, 2);
        }

        internal ILogger RelayLogger { get; }
        internal ILogger EventLogger { get; }
        internal void NoteEventThread() => Note(2);
        private void Note(int role) => _roles.AddOrUpdate(GetCurrentThreadId(), role, (_, previous) => previous | role);

        internal string Group(uint id, string name, string? startModule)
        {
            if (name.StartsWith("cpu-cost-upstream", StringComparison.Ordinal)) return "harness-upstream";
            if (name == "cpu-cost-controller") return "harness-controller";
            if (name == "cpu-cost-gpu-counters") return "harness-gpu-counters";
            if (name == "playback-smoke-offscreen-window") return "harness-window";
            var role = _roles.GetValueOrDefault(id);
            if (name.Contains(".NET TP", StringComparison.Ordinal) || name.Contains("ThreadPool", StringComparison.Ordinal))
                return "managed-threadpool";
            if (role == 2 || name is ".NET Long Running Task" or ".NET Long Task") return "managed-mpv-events";
            var lower = name.ToLowerInvariant();
            if (lower is "core" or "mpv" or "mpv/core" or "mpv/mpv") return "mpv-core";
            if (lower.Contains("demux", StringComparison.Ordinal)) return "mpv-demux";
            if (lower.StartsWith("av:", StringComparison.Ordinal) || lower.StartsWith("mpv/vd", StringComparison.Ordinal) || lower.Contains("avcodec", StringComparison.Ordinal)
                || lower.Contains("ffmpeg", StringComparison.Ordinal)) return "mpv-video-decode";
            if (lower == "vo" || lower.StartsWith("mpv/vo", StringComparison.Ordinal) || lower.StartsWith("mpv/gpu", StringComparison.Ordinal)) return "mpv-video-output";
            if (lower == "ao" || lower.StartsWith("mpv/ao", StringComparison.Ordinal) || lower.StartsWith("mpv/audio", StringComparison.Ordinal)) return "mpv-audio-output";
            if (lower == "curl") return "mpv-curl";
            if (lower.StartsWith("lua/", StringComparison.Ordinal)) return "mpv-" + lower;
            if (lower is "worker" or "opener" or "dnd") return "mpv-" + lower;
            if (lower.StartsWith("mpv/", StringComparison.Ordinal)) return "mpv-other";
            if (lower.StartsWith(".net", StringComparison.Ordinal)) return "managed-other";
            if (name == "<unnamed>") return startModule is null ? "unnamed-unknown" : "unnamed-module/" + startModule;
            return "other";
        }

        private sealed class RoleLogger(ThreadRoles roles, int role) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                // Record only task/thread identity. Do not format native messages, URLs, or local paths.
                roles.Note(role);
            }
        }
    }

    private sealed class ThreadCpuSampler(ThreadRoles roles) : IDisposable
    {
        private readonly Dictionary<(uint Id, long Created), ThreadHandle> _threads = [];
        private readonly List<ModuleSpan> _modules = [];
        internal List<string> Errors { get; } = [];

        private void RefreshModules(Process process)
        {
            _modules.Clear();
            try
            {
                foreach (ProcessModule module in process.Modules)
                {
                    var start = (ulong)(nuint)module.BaseAddress;
                    _modules.Add(new(start, start + (uint)module.ModuleMemorySize, module.ModuleName.ToLowerInvariant()));
                    module.Dispose();
                }
            }
            catch (Win32Exception ex)
            {
                Errors.Add(FormattableString.Invariant($"Process.Modules error={ex.NativeErrorCode}; unmatched start addresses remain unknown"));
            }
        }

        internal void Discover()
        {
            using var process = Process.GetCurrentProcess();
            var refreshModules = _modules.Count == 0;
            foreach (ProcessThread thread in process.Threads)
            {
                var id = (uint)thread.Id;
                thread.Dispose();
                // Start-address queries also require QUERY_INFORMATION; a limited handle still allows CPU accounting.
                var handle = OpenThread(0x00100840, false, id);
                if (handle == 0) handle = OpenThread(0x00100800, false, id);
                if (handle == 0)
                {
                    Errors.Add(FormattableString.Invariant($"OpenThread id={id} error={Marshal.GetLastPInvokeError()}"));
                    continue;
                }

                if (!GetThreadTimes(handle, out var created, out _, out _, out _))
                {
                    Errors.Add(FormattableString.Invariant($"GetThreadTimes id={id} error={Marshal.GetLastPInvokeError()}"));
                    _ = CloseHandle(handle);
                    continue;
                }

                if (_threads.ContainsKey((id, created))) _ = CloseHandle(handle);
                else
                {
                    var status = NtQueryInformationThread(handle, 9, out var address, (uint)IntPtr.Size, out _);
                    _threads.Add((id, created), new(handle, id, created, status >= 0 ? address : 0, status));
                    var start = (ulong)(nuint)address;
                    if (status >= 0 && start != 0 && !_modules.Any(module => start >= module.Start && start < module.End)) refreshModules = true;
                }
            }

            // Modules are stable during a pass; refresh only when a new thread points outside the cached ranges.
            if (refreshModules) RefreshModules(process);
        }

        internal List<ThreadPoint> Capture()
        {
            Discover();
            var result = new List<ThreadPoint>(_threads.Count);
            foreach (var thread in _threads.Values)
            {
                if (!GetThreadTimes(thread.Handle, out _, out var exited, out var kernel, out var user))
                    throw new InvalidOperationException("GetThreadTimes failed for a retained thread handle.");
                var error = GetThreadDescription(thread.Handle, out var description);
                if (error < 0) throw new InvalidOperationException("GetThreadDescription failed for a retained thread handle.");
                try
                {
                    var name = Marshal.PtrToStringUni(description);
                    if (!string.IsNullOrEmpty(name)) thread.Name = name;
                }
                finally { if (description != 0) _ = LocalFree(description); }
                var address = (ulong)(nuint)thread.StartAddress;
                var module = address == 0 ? null : _modules.FirstOrDefault(item => address >= item.Start && address < item.End)?.Name;
                result.Add(new(thread.Id, thread.Created, thread.Name, roles.Group(thread.Id, thread.Name, module), kernel / 10000d, user / 10000d, exited != 0,
                    address == 0 ? null : "0x" + address.ToString("X", CultureInfo.InvariantCulture), module,
                    "0x" + unchecked((uint)thread.StartQueryStatus).ToString("X8", CultureInfo.InvariantCulture)));
            }

            return result;
        }

        internal bool HasNamedMpvThreads() => _threads.Values.Any(thread => thread.Name is "core" or "mpv/core")
            && _threads.Values.Any(thread => thread.Name is "vo" or "mpv/vo");

        public void Dispose()
        {
            foreach (var thread in _threads.Values) _ = CloseHandle(thread.Handle);
        }

        private sealed record ModuleSpan(ulong Start, ulong End, string Name);

        private sealed class ThreadHandle(nint handle, uint id, long created, nint startAddress, int startQueryStatus)
        {
            internal nint Handle { get; } = handle;
            internal uint Id { get; } = id;
            internal long Created { get; } = created;
            internal string Name { get; set; } = "<unnamed>";
            internal nint StartAddress { get; } = startAddress;
            internal int StartQueryStatus { get; } = startQueryStatus;
        }
    }

    private sealed record ThreadPoint(uint Id, long Created, string Name, string Group, double KernelMs, double UserMs, bool Exited,
        string? StartAddress, string? StartModule, string StartQueryStatus);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQueryInformationThread(nint thread, int informationClass, out nint information, uint informationLength, out uint returnLength);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenThread(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetThreadDescription(nint thread, out nint description);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetCurrentProcess();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);
}
