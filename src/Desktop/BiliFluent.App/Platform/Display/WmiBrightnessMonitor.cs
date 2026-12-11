// Copyright (c) BiliFluent. All rights reserved.

using BiliCopilot.UI.Controls.Core;
using System.Runtime.InteropServices;

namespace BiliCopilot.UI.Platform.Display;

/// <summary>Controls an active integrated panel via root\WMI. Owns COM objects on the drag worker thread.</summary>
internal sealed unsafe partial class WmiBrightnessMonitor : IScreenBrightnessMonitor
{
    private const string MethodClass = "WmiMonitorBrightnessMethods";
    private const string SetMethod = "WmiSetBrightness";
    private const ushort VtI4 = 3;
    private const ushort VtBstr = 8;
    private const ushort VtBool = 11;
    private const ushort VtUi1 = 17;
    private const ushort VtUi4 = 19;
    private const ushort VtArray = 0x2000;
    private static readonly Guid WbemLocatorClass = new("4590F811-1D3A-11D0-891F-00AA004B2E24");
    private static readonly Guid WbemLocatorInterface = new("DC12A687-737F-11CF-884D-00AA004B2E24");

    private readonly ComHandle _services;
    private readonly ComHandle _input;
    private readonly string _instancePath;

    private WmiBrightnessMonitor(ComHandle services, ComHandle input, string instancePath, byte current, byte[] levels)
        => (_services, _input, _instancePath, CurrentBrightness, Levels) = (services, input, instancePath, current, levels);

    public byte CurrentBrightness { get; }
    public IReadOnlyList<byte> Levels { get; }

    internal static IScreenBrightnessMonitor? TryOpen()
    {
        const uint coinitMultithreaded = 0;
        if (CoInitializeEx(0, coinitMultithreaded) < 0) return null;

        ComHandle services = default;
        ComHandle input = default;
        var transferred = false;
        try
        {
            services = Connect();
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var methods = Query(services.Value, MethodClass))
            {
                while (TryNext(methods.Value, out var method))
                {
                    using (method)
                    {
                        if (IsActive(method.Value) && ReadString(method.Value, "InstanceName") is { Length: > 0 } name
                            && ReadString(method.Value, "__RELPATH") is { Length: > 0 } path)
                            paths.TryAdd(name, path);
                    }
                }
            }

            if (paths.Count == 0) return null;
            using var brightness = Query(services.Value, "WmiMonitorBrightness");
            while (TryNext(brightness.Value, out var panel))
            {
                using (panel)
                {
                    if (!IsActive(panel.Value) || ReadString(panel.Value, "InstanceName") is not { Length: > 0 } name
                        || !paths.TryGetValue(name, out var path) || ReadCurrent(panel.Value) is not { } current
                        || ReadLevels(panel.Value) is not { Length: > 0 } levels) continue;

                    input = CreateMethodInput(services.Value);
                    var monitor = new WmiBrightnessMonitor(services, input, path, current, levels);
                    transferred = true;
                    return monitor;
                }
            }

            return null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            if (!transferred)
            {
                input.Dispose();
                services.Dispose();
                CoUninitialize();
            }
        }
    }

    public bool TrySetBrightness(byte level)
    {
        try
        {
            // WMI uses VT_I4 for CIM_UINT32 and VT_UI1 for CIM_UINT8.
            Put(_input.Value, "Timeout", new Variant { Type = VtI4, Integer = 0 });
            Put(_input.Value, "Brightness", new Variant { Type = VtUi1, Byte = level });
            using var path = new Bstr(_instancePath);
            using var method = new Bstr(SetMethod);
            var execute = (delegate* unmanaged[Stdcall]<nint, nint, nint, int, nint, nint, ref nint, nint, int>)Slot(_services.Value, 24); // IWbemServices::ExecMethod
            nint result = 0;
            var hr = execute(_services.Value, path.Value, method.Value, 0, 0, _input.Value, ref result, 0);
            using var output = new ComHandle(result);
            Check(hr);
            if (result == 0) return false;
            var value = Get(result, "ReturnValue");
            try { return value.Type is VtI4 or VtUi4 && value.Integer == 0; }
            finally { _ = VariantClear(&value); }
        }
        catch (COMException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _input.Dispose();
        _services.Dispose();
        CoUninitialize();
    }

    private static ComHandle Connect()
    {
        const uint clsctxInprocServer = 1;
        Check(CoCreateInstance(in WbemLocatorClass, 0, clsctxInprocServer, in WbemLocatorInterface, out var locator));
        using var owner = new ComHandle(locator);
        using var resource = new Bstr(@"root\WMI");
        var connect = (delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nint, int, nint, nint, nint*, int>)Slot(locator, 3); // IWbemLocator::ConnectServer
        const int useMaxWait = 0x80;
        nint services = 0;
        try
        {
            Check(connect(locator, resource.Value, 0, 0, 0, useMaxWait, 0, 0, &services));
            const uint authnWinnt = 10, authzNone = 0, authnLevelCall = 3, impersonate = 3;
            Check(CoSetProxyBlanket(services, authnWinnt, authzNone, 0, authnLevelCall, impersonate, 0, 0));
            return new ComHandle(services);
        }
        catch
        {
            new ComHandle(services).Dispose();
            throw;
        }
    }

    private static ComHandle Query(nint services, string className)
    {
        using var language = new Bstr("WQL");
        using var query = new Bstr($"SELECT * FROM {className}");
        var execute = (delegate* unmanaged[Stdcall]<nint, nint, nint, int, nint, nint*, int>)Slot(services, 20); // IWbemServices::ExecQuery
        const int returnImmediatelyAndForwardOnly = 0x10 | 0x20;
        nint enumerator = 0;
        Check(execute(services, language.Value, query.Value, returnImmediatelyAndForwardOnly, 0, &enumerator));
        return new ComHandle(enumerator);
    }

    private static bool TryNext(nint enumerator, out ComHandle instance)
    {
        var next = (delegate* unmanaged[Stdcall]<nint, int, uint, out nint, out uint, int>)Slot(enumerator, 4); // IEnumWbemClassObject::Next
        const int timeoutMilliseconds = 2000;
        Check(next(enumerator, timeoutMilliseconds, 1, out var result, out var count));
        instance = new ComHandle(result);
        return count == 1;
    }

    private static ComHandle CreateMethodInput(nint services)
    {
        using var classPath = new Bstr(MethodClass);
        var getObject = (delegate* unmanaged[Stdcall]<nint, nint, int, nint, nint*, nint, int>)Slot(services, 6); // IWbemServices::GetObject
        nint methodClass = 0;
        Check(getObject(services, classPath.Value, 0, 0, &methodClass, 0));
        using var classOwner = new ComHandle(methodClass);
        var getMethod = (delegate* unmanaged[Stdcall]<nint, char*, int, nint*, nint, int>)Slot(methodClass, 19); // IWbemClassObject::GetMethod
        nint signature = 0;
        fixed (char* name = SetMethod)
            Check(getMethod(methodClass, name, 0, &signature, 0));
        using var signatureOwner = new ComHandle(signature);
        var spawn = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(signature, 15); // IWbemClassObject::SpawnInstance
        nint instance = 0;
        Check(spawn(signature, 0, &instance));
        return new ComHandle(instance);
    }

    private static Variant Get(nint instance, string property)
    {
        var get = (delegate* unmanaged[Stdcall]<nint, char*, int, Variant*, nint, nint, int>)Slot(instance, 4); // IWbemClassObject::Get
        Variant value = default;
        fixed (char* name = property)
            Check(get(instance, name, 0, &value, 0, 0));
        return value;
    }

    private static void Put(nint instance, string property, Variant value)
    {
        var put = (delegate* unmanaged[Stdcall]<nint, char*, int, Variant*, int, int>)Slot(instance, 5); // IWbemClassObject::Put
        fixed (char* name = property)
            Check(put(instance, name, 0, &value, 0));
    }

    private static bool IsActive(nint instance)
    {
        var value = Get(instance, "Active");
        try { return value.Type == VtBool && value.Boolean != 0; }
        finally { _ = VariantClear(&value); }
    }

    private static string? ReadString(nint instance, string property)
    {
        var value = Get(instance, property);
        try { return value.Type == VtBstr && value.Pointer != 0 ? Marshal.PtrToStringBSTR(value.Pointer) : null; }
        finally { _ = VariantClear(&value); }
    }

    private static byte? ReadCurrent(nint instance)
    {
        var value = Get(instance, "CurrentBrightness");
        try { return value.Type == VtUi1 && value.Byte <= 100 ? value.Byte : null; }
        finally { _ = VariantClear(&value); }
    }

    private static byte[]? ReadLevels(nint instance)
    {
        var value = Get(instance, "Level");
        try
        {
            var array = value.Pointer;
            if (value.Type != (VtArray | VtUi1) || array == 0 || SafeArrayGetDim(array) != 1) return null;
            Check(SafeArrayGetLBound(array, 1, out var lower));
            Check(SafeArrayGetUBound(array, 1, out var upper));
            var length = (long)upper - lower + 1;
            if (length is <= 0 or > 256) return null;
            Check(SafeArrayAccessData(array, out var data));
            try { return new ReadOnlySpan<byte>((void*)data, (int)length).ToArray().Where(level => level <= 100).ToArray(); }
            finally { _ = SafeArrayUnaccessData(array); }
        }
        finally { _ = VariantClear(&value); }
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    private static void Check(int hr)
    {
        if (hr < 0) throw new COMException("WMI brightness operation failed.", hr);
    }

    private readonly struct ComHandle(nint value) : IDisposable
    {
        internal nint Value { get; } = value;
        public void Dispose()
        {
            if (Value != 0)
                _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(Value, 2))(Value); // IUnknown::Release
        }
    }

    private readonly struct Bstr(string text) : IDisposable
    {
        internal nint Value { get; } = Marshal.StringToBSTR(text);
        public void Dispose() => Marshal.FreeBSTR(Value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VariantRecord
    {
        public nint Data;
        public nint RecordInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public short Boolean;
        [FieldOffset(8)] public byte Byte;
        [FieldOffset(8)] public int Integer;
        [FieldOffset(8)] public nint Pointer;
        // BRECORD gives the native union its full size on both pointer widths.
        [FieldOffset(8)] public VariantRecord Record;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint concurrency);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("ole32.dll")]
    private static partial int CoSetProxyBlanket(nint proxy, uint authn, uint authz, nint principal, uint authnLevel, uint impLevel, nint auth, uint capabilities);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("oleaut32.dll")]
    private static partial int VariantClear(Variant* value);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("oleaut32.dll")]
    private static partial uint SafeArrayGetDim(nint array);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetLBound(nint array, uint dimension, out int bound);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetUBound(nint array, uint dimension, out int bound);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayAccessData(nint array, out nint data);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayUnaccessData(nint array);
}
