// Copyright (c) BiliFluent. All rights reserved.

using System.Runtime.InteropServices;

namespace BiliCopilot.UI.Controls.Danmaku;

/// <summary>Reads the current display mode of the monitor containing the player window.</summary>
internal static unsafe partial class DisplayRefreshRateHelper
{
    private const uint MonitorDefaultToNearest = 2;
    private const uint EnumCurrentSettings = uint.MaxValue;
    private const int DefaultRefreshRate = 60;

    internal static int GetRefreshRate(nint hwnd)
    {
        if (hwnd == 0) return DefaultRefreshRate;
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == 0) return DefaultRefreshRate;

        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (!GetMonitorInfoW(monitor, &info)) return DefaultRefreshRate;
        var mode = new DisplayMode { Size = (ushort)sizeof(DisplayMode) };
        if (!EnumDisplaySettingsW(info.DeviceName, EnumCurrentSettings, &mode)
            || mode.DisplayFrequency <= 1) return DefaultRefreshRate;

        return (int)Math.Clamp(mode.DisplayFrequency, 24u, 480u);
    }

    // MONITORINFOEXW and DEVMODEW are fixed-size native structures. Only the fields used here
    // are projected; the remaining bytes are still reserved for the native API to populate.
    [StructLayout(LayoutKind.Explicit, Size = 104)]
    private struct MonitorInfo
    {
        [FieldOffset(0)]
        internal uint Size;
        [FieldOffset(40)]
        internal fixed char DeviceName[32];
    }

    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DisplayMode
    {
        [FieldOffset(68)]
        internal ushort Size;
        [FieldOffset(184)]
        internal uint DisplayFrequency;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, MonitorInfo* info);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettingsW(char* deviceName, uint modeNumber, DisplayMode* mode);
}
