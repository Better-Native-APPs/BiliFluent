// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Resolvers;
using System.Runtime.InteropServices;

namespace BiliCopilot.UI.Toolkits;

internal static partial class DxgiRenderAdapterQuery
{
    private const uint DxgiAdapterFlagSoftware = 2;
    private const uint MicrosoftBasicVendorId = 0x1414;

    private static readonly Lazy<DxgiAdapterEntry[]> _adapters = new(EnumerateAdapters);
    private static readonly Lazy<RenderAdapterInfo> _adapter = new(QueryAdapter);

    internal static Task<RenderAdapterInfo> GetAsync() => Task.Run(() => _adapter.Value);

    internal static Task<DxgiAdapterEntry?> GetDefaultAdapterEntryAsync()
        => Task.Run(() => _adapters.Value.Length > 0 ? SelectDefaultAdapter(_adapters.Value) : (DxgiAdapterEntry?)null);

    internal static RenderAdapterSelection TryQueryAdapter(string? preferredAdapterName)
        => SelectAdapter(_adapters.Value, preferredAdapterName);

    internal static Task<RenderAdapterSelection> TryQueryAdapterAsync(string? preferredAdapterName)
        => Task.Run(() => TryQueryAdapter(preferredAdapterName));

    internal static RenderAdapterSelection SelectAdapter(IReadOnlyList<DxgiAdapterEntry> adapters, string? preferredAdapterName)
    {
        var normalized = MpvRenderProfilePolicy.NormalizeAdapterPreference(preferredAdapterName);
        var wasPreferredRequested = normalized is not null;
        if (adapters.Count == 0)
        {
            return new(default, null, AdapterMatched: false, WasPreferredRequested: wasPreferredRequested);
        }

        if (normalized is not null)
        {
            for (var i = 0; i < adapters.Count; i++)
            {
                var candidate = adapters[i];
                var candidateName = candidate.Description.Trim();
                if (candidateName.Length > 0 && string.Equals(candidateName, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return new(candidate.ToRenderAdapterInfo(), candidateName, AdapterMatched: true, WasPreferredRequested: true);
                }
            }

            var fallback = SelectDefaultAdapter(adapters);
            return new(fallback.ToRenderAdapterInfo(), MatchedAdapterName: null, AdapterMatched: false, WasPreferredRequested: true);
        }

        var selected = SelectDefaultAdapter(adapters);
        return new(selected.ToRenderAdapterInfo(), MatchedAdapterName: null, AdapterMatched: true, WasPreferredRequested: false);
    }

    private static RenderAdapterInfo QueryAdapter()
        => SelectAdapter(_adapters.Value, preferredAdapterName: null).Adapter;

    private static DxgiAdapterEntry SelectDefaultAdapter(IReadOnlyList<DxgiAdapterEntry> adapters)
    {
        for (var i = 0; i < adapters.Count; i++)
        {
            var entry = adapters[i];
            if (!entry.IsSoftware && entry.VendorId != MicrosoftBasicVendorId)
            {
                return entry;
            }
        }

        return adapters[0];
    }

    private static unsafe DxgiAdapterEntry[] EnumerateAdapters()
    {
        nint factory = 0;
        try
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1.
            if (CreateDXGIFactory1(in iid, out factory) < 0 || factory == 0)
            {
                return [];
            }

            var factoryVtable = *(nint**)factory;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, out nint, int>)factoryVtable[12];
            var results = new List<DxgiAdapterEntry>();

            // Query adapter 0 first (mpv's default D3D11 device), then enumerate any remaining adapters.
            nint adapter = 0;
            try
            {
                if (enumAdapters1(factory, 0, out adapter) < 0 || adapter == 0)
                {
                    return [];
                }

                if (TryReadAdapterDescription(adapter, out var firstEntry))
                {
                    results.Add(firstEntry);
                }
            }
            finally
            {
                Release(adapter);
            }

            for (uint index = 1; ; index++)
            {
                nint nextAdapter = 0;
                try
                {
                    if (enumAdapters1(factory, index, out nextAdapter) < 0 || nextAdapter == 0)
                    {
                        break;
                    }

                    if (TryReadAdapterDescription(nextAdapter, out var entry))
                    {
                        results.Add(entry);
                    }
                }
                finally
                {
                    Release(nextAdapter);
                }
            }

            return [.. results];
        }
        catch (DllNotFoundException)
        {
            return [];
        }
        catch (EntryPointNotFoundException)
        {
            return [];
        }
        finally
        {
            Release(factory);
        }
    }

    private static unsafe bool TryReadAdapterDescription(nint adapter, out DxgiAdapterEntry entry)
    {
        var adapterVtable = *(nint**)adapter;
        var getDesc1 = (delegate* unmanaged[Stdcall]<nint, AdapterDescription*, int>)adapterVtable[10];
        AdapterDescription description = default;
        if (getDesc1(adapter, &description) < 0)
        {
            entry = default;
            return false;
        }

        var span = new ReadOnlySpan<char>(description.Description, 128);
        var nullIndex = span.IndexOf('\0');
        var name = (nullIndex >= 0 ? span[..nullIndex] : span).Trim().ToString();
        var isSoftware = (description.Flags & DxgiAdapterFlagSoftware) != 0 || description.VendorId == MicrosoftBasicVendorId;
        entry = new(name, description.VendorId, (ulong)description.DedicatedVideoMemory, isSoftware);
        return true;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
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
