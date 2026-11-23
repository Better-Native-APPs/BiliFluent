// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Resolvers;
using System.Runtime.InteropServices;

namespace BiliCopilot.UI.Toolkits;

internal static partial class DxgiRenderAdapterQuery
{
    private static readonly Lazy<RenderAdapterInfo> _adapter = new(QueryAdapter);

    internal static Task<RenderAdapterInfo> GetAsync() => Task.Run(() => _adapter.Value);

    private static unsafe RenderAdapterInfo QueryAdapter()
    {
        nint factory = 0;
        try
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1.
            if (CreateDXGIFactory1(in iid, out factory) < 0 || factory == 0)
            {
                return default;
            }

            var factoryVtable = *(nint**)factory;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, out nint, int>)factoryVtable[12];
            nint adapter = 0;
            try
            {
                // mpv's default D3D11 device is DXGI adapter zero.
                if (enumAdapters1(factory, 0, out adapter) < 0 || adapter == 0)
                {
                    return default;
                }

                var adapterVtable = *(nint**)adapter;
                var getDesc1 = (delegate* unmanaged[Stdcall]<nint, out AdapterDescription, int>)adapterVtable[10];
                if (getDesc1(adapter, out var description) < 0)
                {
                    return default;
                }

                return new(true, description.VendorId, (ulong)description.DedicatedVideoMemory);
            }
            finally
            {
                Release(adapter);
            }
        }
        catch (DllNotFoundException)
        {
            return default;
        }
        catch (EntryPointNotFoundException)
        {
            return default;
        }
        finally
        {
            Release(factory);
        }
    }

    private static unsafe void Release(nint instance)
    {
        if (instance != 0)
        {
            var release = (delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)instance)[2];
            _ = release(instance);
        }
    }

    [LibraryImport("dxgi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CreateDXGIFactory1(in Guid iid, out nint factory);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct AdapterDescription
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubsystemId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
        public uint Flags;
    }
}
