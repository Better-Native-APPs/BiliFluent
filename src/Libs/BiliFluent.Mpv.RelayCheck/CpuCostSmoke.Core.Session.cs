// Copyright (c) BiliFluent. All rights reserved.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BiliFluent.Mpv.RelayCheck;

internal static partial class CpuCostSmoke
{
    private static unsafe CoreSession ReadCoreSession()
    {
        if (!OperatingSystem.IsWindows()) return new(false, "Windows is required", false, -1, 0, 0, 0, null);
        using var process = Process.GetCurrentProcess();
        var connection = -1;
        if (WTSQuerySessionInformationW(0, process.SessionId, 8, out var buffer, out var bytes))
        {
            try { if (bytes >= sizeof(int)) connection = Marshal.ReadInt32(buffer); }
            finally { WTSFreeMemory(buffer); }
        }
        var remote = GetSystemMetrics(0x1000) != 0;
        string? desktopName = null;
        var desktop = OpenInputDesktop(0, false, 1); // DESKTOP_READOBJECTS; never creates or activates a window.
        if (desktop != 0)
        {
            try
            {
                var name = stackalloc char[256];
                new Span<char>(name, 256).Clear();
                if (GetUserObjectInformationW(desktop, 2, name, 512, out _)) desktopName = Marshal.PtrToStringUni((nint)name);
            }
            finally { _ = CloseDesktop(desktop); }
        }
        var mode = stackalloc byte[220];
        new Span<byte>(mode, 220).Clear();
        *(ushort*)(mode + 68) = 220;
        var available = CoreEnumDisplaySettingsW(null, -1, mode);
        var width = available ? *(uint*)(mode + 172) : 0;
        var height = available ? *(uint*)(mode + 176) : 0;
        var hertz = available ? *(uint*)(mode + 184) : 0;
        var reason = connection != 0 ? "session-not-active" : remote ? "remote-desktop-session"
            : !string.Equals(desktopName, "Default", StringComparison.OrdinalIgnoreCase) ? "unlocked-input-desktop-unavailable"
            : width == 0 || height == 0 || hertz < 60 ? "local-display-refresh-or-dimensions-unavailable" : "local-desktop-ready";
        return new(reason == "local-desktop-ready", reason, remote, connection, hertz, width, height, desktopName);
    }

    private sealed record CoreSession(bool Usable, string Reason, bool Remote, int ConnectionState, double DisplayHertz,
        uint DisplayWidth, uint DisplayHeight, string? InputDesktop);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wtsapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformationW(nint server, int session, int informationClass, out nint buffer, out uint bytes);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern void WTSFreeMemory(nint buffer);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(nint desktop);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool GetUserObjectInformationW(nint handle, int index, char* value, uint length, out uint needed);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool CoreEnumDisplaySettingsW(char* device, int index, byte* mode);
}
