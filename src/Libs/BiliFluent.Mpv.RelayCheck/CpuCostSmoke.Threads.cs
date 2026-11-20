// Copyright (c) BiliFluent. All rights reserved.

using System.Collections.Concurrent;
using System.Diagnostics;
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

        internal string Group(uint id, string name)
        {
            if (name.StartsWith("cpu-cost-upstream", StringComparison.Ordinal)) return "harness-upstream";
            if (name == "cpu-cost-controller") return "harness-controller";
            if (name == "playback-smoke-offscreen-window") return "harness-window";
            var role = _roles.GetValueOrDefault(id);
            if (name.Contains(".NET TP", StringComparison.Ordinal) || name.Contains("ThreadPool", StringComparison.Ordinal))
                return role == 1 ? "managed-pool-relay-seen" : role == 2 ? "managed-pool-callback-seen"
                    : role == 3 ? "managed-pool-shared" : "managed-pool-other";
            if (role == 2 || name == ".NET Long Running Task") return "managed-mpv-events";
            var lower = name.ToLowerInvariant();
            if (lower is "mpv" or "mpv/core" or "mpv/mpv") return "mpv-core";
            if (lower.Contains("demux", StringComparison.Ordinal)) return "mpv-demux";
            if (lower.StartsWith("mpv/vd", StringComparison.Ordinal) || lower.Contains("avcodec", StringComparison.Ordinal)
                || lower.Contains("ffmpeg", StringComparison.Ordinal)) return "mpv-video-decode";
            if (lower.StartsWith("mpv/vo", StringComparison.Ordinal) || lower.StartsWith("mpv/gpu", StringComparison.Ordinal)) return "mpv-video-output";
            if (lower.StartsWith("mpv/ao", StringComparison.Ordinal) || lower.StartsWith("mpv/audio", StringComparison.Ordinal)) return "mpv-audio-output";
            if (lower.StartsWith("mpv/", StringComparison.Ordinal)) return "mpv-other";
            if (lower.StartsWith(".net", StringComparison.Ordinal)) return "managed-other";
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
        internal List<string> Errors { get; } = [];

        internal void Discover()
        {
            using var process = Process.GetCurrentProcess();
            foreach (ProcessThread thread in process.Threads)
            {
                var id = (uint)thread.Id;
                thread.Dispose();
                var handle = OpenThread(0x00100800, false, id); // QUERY_LIMITED_INFORMATION | SYNCHRONIZE.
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
                else _threads.Add((id, created), new(handle, id, created));
            }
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
                result.Add(new(thread.Id, thread.Created, thread.Name, roles.Group(thread.Id, thread.Name), kernel / 10000d, user / 10000d, exited != 0));
            }

            return result;
        }

        internal bool HasNamedMpvThreads() => _threads.Values.Any(thread => thread.Name.StartsWith("mpv", StringComparison.OrdinalIgnoreCase));

        public void Dispose()
        {
            foreach (var thread in _threads.Values) _ = CloseHandle(thread.Handle);
        }

        private sealed class ThreadHandle(nint handle, uint id, long created)
        {
            internal nint Handle { get; } = handle;
            internal uint Id { get; } = id;
            internal long Created { get; } = created;
            internal string Name { get; set; } = "<unnamed>";
        }
    }

    private sealed record ThreadPoint(uint Id, long Created, string Name, string Group, double KernelMs, double UserMs, bool Exited);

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
