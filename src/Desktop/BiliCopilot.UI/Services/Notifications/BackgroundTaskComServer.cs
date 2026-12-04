// Copyright (c) BiliFluent. All rights reserved.

using System.Runtime.InteropServices;
using Windows.ApplicationModel.Background;
using WinRT;

namespace BiliCopilot.UI.Services.Notifications;

/// <summary>
/// Minimal COM out-of-process class-factory host for Windows App SDK background task activation.
/// Keeps the headless process alive only until the background task finishes (or a hard timeout elapses),
/// then revokes the COM class object and exits without starting WinUI XAML.
/// </summary>
internal static class BackgroundTaskComServer
{
    public const string ServerArgument = "-RegisterForBGTaskServer";

    private const uint ClsCtxLocalServer = 0x4;
    private const uint RegClsMultipleUse = 0x1;
    private const int ClassENoAggregation = unchecked((int)0x80040110);
    private static readonly TimeSpan HardLifetimeCap = TimeSpan.FromSeconds(45);

    private static ManualResetEventSlim? _completedEvent;

    public static void SignalCompleted()
        => _completedEvent?.Set();

    public static void Run(Guid taskClsid)
    {
        using var completed = new ManualResetEventSlim(false);
        _completedEvent = completed;
        var factory = new BackgroundTaskClassFactory();
        var clsid = taskClsid;
        uint cookie = 0;

        try
        {
            var hr = CoRegisterClassObject(ref clsid, factory, ClsCtxLocalServer, RegClsMultipleUse, out cookie);
            if (hr < 0)
            {
                return;
            }

            completed.Wait(HardLifetimeCap);
        }
        finally
        {
            _completedEvent = null;
            if (cookie != 0)
            {
                _ = CoRevokeClassObject(cookie);
            }
        }
    }

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoRegisterClassObject(
        ref Guid rclsid,
        [MarshalAs(UnmanagedType.Interface)] IClassFactory pUnk,
        uint dwClsContext,
        uint flags,
        out uint lpdwRegister);

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoRevokeClassObject(uint dwRegister);

    [ComImport]
    [ComVisible(false)]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("00000001-0000-0000-C000-000000000046")]
    private interface IClassFactory
    {
        [PreserveSig]
        int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject);

        [PreserveSig]
        int LockServer(bool fLock);
    }

    private sealed class BackgroundTaskClassFactory : IClassFactory
    {
        public int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject)
        {
            ppvObject = IntPtr.Zero;
            if (pUnkOuter != IntPtr.Zero)
            {
                return ClassENoAggregation;
            }

            var task = new VideoMomentBackgroundTask();
            var taskPtr = MarshalInterface<IBackgroundTask>.FromManaged(task);
            if (riid == typeof(IBackgroundTask).GUID)
            {
                ppvObject = taskPtr;
                return 0;
            }

            var hr = Marshal.QueryInterface(taskPtr, in riid, out ppvObject);
            Marshal.Release(taskPtr);
            return hr;
        }

        public int LockServer(bool fLock) => 0;
    }
}
