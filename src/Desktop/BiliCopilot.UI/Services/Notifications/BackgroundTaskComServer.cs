// Copyright (c) BiliFluent. All rights reserved.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.ApplicationModel.Background;
using WinRT;

namespace BiliCopilot.UI.Services.Notifications;

/// <summary>
/// Minimal COM out-of-process class-factory host for Windows App SDK background task activation.
/// Uses source-generated COM wrappers so Release/trimming builds stay free of built-in COM interop warnings.
/// </summary>
internal static partial class BackgroundTaskComServer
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
        var wrappers = new StrategyBasedComWrappers();
        var factory = new BackgroundTaskClassFactory();
        var factoryUnknown = IntPtr.Zero;
        uint cookie = 0;

        try
        {
            factoryUnknown = wrappers.GetOrCreateComInterfaceForObject(factory, CreateComInterfaceFlags.None);
            var hr = CoRegisterClassObject(in taskClsid, factoryUnknown, ClsCtxLocalServer, RegClsMultipleUse, out cookie);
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

            if (factoryUnknown != IntPtr.Zero)
            {
                Marshal.Release(factoryUnknown);
            }
        }
    }

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoRegisterClassObject(
        in Guid rclsid,
        IntPtr pUnk,
        uint dwClsContext,
        uint flags,
        out uint lpdwRegister);

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoRevokeClassObject(uint dwRegister);

    [GeneratedComInterface]
    [Guid("00000001-0000-0000-C000-000000000046")]
    internal partial interface IClassFactory
    {
        [PreserveSig]
        int CreateInstance(IntPtr pUnkOuter, in Guid riid, out IntPtr ppvObject);

        [PreserveSig]
        int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock);
    }

    [GeneratedComClass]
    internal sealed partial class BackgroundTaskClassFactory : IClassFactory
    {
        public int CreateInstance(IntPtr pUnkOuter, in Guid riid, out IntPtr ppvObject)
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
