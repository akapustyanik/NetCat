using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace WfpPrototype;

/// <summary>Policy description for the prototype: which EXEs are permitted, everything else blocked.</summary>
public sealed class WfpPolicyOptions
{
    /// <summary>Absolute paths of executables allowed to initiate outbound connections.</summary>
    public List<string> PermittedExePaths { get; } = new();

    /// <summary>Also permit IPv4/IPv6 LAN-range destinations (off by default in the first prototype).</summary>
    public bool PermitLan { get; set; }

    /// <summary>Weight for permit filters (higher = evaluated first within the sublayer).</summary>
    public ulong PermitWeight { get; set; } = 100;

    /// <summary>Weight for the catch-all block filter (lower than permits).</summary>
    public ulong BlockWeight { get; set; } = 10;
}

/// <summary>
/// Manages the NetCat WFP provider / sublayer / filters.
///
/// Design (confirmed with the user):
///  - One persistent provider + one persistent sublayer owned by NetCat.
///  - Inside the sublayer: PERMIT filters for each trusted EXE (matched by ALE_APP_ID)
///    at a HIGH weight, and one BLOCK filter (no conditions = match all) at a LOW weight.
///    Within a sublayer, higher weight is evaluated first, so a permit wins for matching
///    traffic while the block catches everything else.
///  - These are SOFT filters inside our own sublayer: they do not override other
///    providers' blocks (no CLEAR_ACTION_RIGHT on the permit path), they only add NetCat's
///    own allow/deny decision. This is intentional — we must not bypass third-party
///    (WF/AV) protections.
///  - Persistent flags so the rules survive process crash and reboot; cleanup is by key.
/// </summary>
public sealed class WfpPolicyManager : IDisposable
{
    // Deterministic, fixed identities for the NetCat prototype. Chosen by us because
    // FwpmProviderAdd0 / FwpmSubLayerAdd0 have no out-key parameter.
    public static readonly Guid ProviderKey = new("6f1c2b7a-93d4-4e5b-8a1c-2d3e4f5a6b7c");
    public static readonly Guid SubLayerKey = new("6f1c2b7a-93d4-4e5b-8a1c-2d3e4f5a6b7d");
    public static readonly Guid BlockFilterKeyV4 = new("6f1c2b7a-93d4-4e5b-8a1c-2d3e4f5a6b7e");
    public static readonly Guid BlockFilterKeyV6 = new("6f1c2b7a-93d4-4e5b-8a1c-2d3e4f5a6b7f");

    private const string ProviderName = "NetCat WFP Prototype";
    private const string SubLayerName = "NetCat Prototype SubLayer";

    private IntPtr _engine;
    private bool _engineOpen;

    public bool IsEngineOpen => _engineOpen;

    /// <summary>Derive a deterministic filter key from a layer + executable path (so cleanup works without enumeration).</summary>
    public static Guid PermitFilterKey(Guid layerKey, string exePath)
    {
        // Stable, case-insensitive derivation. WFP only requires the key to be unique.
        // The layer is folded in so the V4 and V6 permit filters for the same exe get distinct keys.
        var normalized = exePath.Trim().ToLowerInvariant();
        var combined = layerKey.ToString("D") + "|" + normalized;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(combined));
        var guidBytes = new byte[16];
        Array.Copy(hash, guidBytes, 16);
        // Set RFC 4122 version 4 + variant bits so it is a well-formed GUID.
        guidBytes[7] = (byte)((guidBytes[7] & 0x0F) | 0x40);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes);
    }

    // ---- Engine lifecycle ----------------------------------------------------

    public void OpenEngine()
    {
        if (_engineOpen) return;
        uint rc = WfpNative.FwpmEngineOpen0(
            serverName: null,
            authnService: Wfp.RpcCAuthnDefault,
            authIdentity: IntPtr.Zero,
            session: IntPtr.Zero,
            engineHandle: out _engine);
        WfpNative.Check(rc, "FwpmEngineOpen0");
        _engineOpen = true;
    }

    public void CloseEngine()
    {
        if (!_engineOpen) return;
        uint rc = WfpNative.FwpmEngineClose0(_engine);
        _engineOpen = false;
        // Close is best-effort; log but do not throw (handle may already be gone).
        if (rc != 0) Console.Error.WriteLine($"[warn] FwpmEngineClose0 returned 0x{rc:X8}");
    }

    // FWP error codes are object-specific (winerror.h). "Already exists" is one
    // generic code; "not found" has a distinct code per object type, so deleting a
    // missing filter/provider/sublayer must each be tolerated for install/uninstall
    // to stay idempotent (crash recovery, re-runs). Authoritative values:
    //   FWP_E_ALREADY_EXISTS     = 0x80320009
    //   FWP_E_FILTER_NOT_FOUND   = 0x80320003
    //   FWP_E_PROVIDER_NOT_FOUND = 0x80320005
    //   FWP_E_SUBLAYER_NOT_FOUND = 0x80320007
    //   FWP_E_NOT_FOUND          = 0x80320008
    // Win32-mapped equivalents accepted too: ERROR_ALREADY_EXISTS = 0x800700B7,
    // ERROR_ELEMENT_NOT_FOUND = 0x80070490.
    static bool IsAlreadyExists(uint rc) => rc == 0x80320009 || rc == 0x800700B7;
    static bool IsNotFound(uint rc) =>
        rc == 0x80320003 || rc == 0x80320005 || rc == 0x80320007 || rc == 0x80320008 || rc == 0x80070490;

    // ---- Provider / sublayer -------------------------------------------------

    public void EnsureProvider()
    {
        var provider = default(FWPM_PROVIDER0);
        provider.providerKey = ProviderKey;
        provider.flags = Wfp.ProviderFlagPersistent;
        IntPtr namePtr = Marshal.StringToHGlobalUni(ProviderName);
        try
        {
            provider.displayData.name = namePtr;
            uint rc = WfpNative.FwpmProviderAdd0(_engine, ref provider, IntPtr.Zero);
            // Already-exists is acceptable on re-run / crash recovery (idempotent install).
            if (rc != 0 && !IsAlreadyExists(rc))
                WfpNative.Check(rc, "FwpmProviderAdd0");
        }
        finally
        {
            Marshal.FreeHGlobal(namePtr);
        }
    }

    public void RemoveProvider()
    {
        var key = ProviderKey;
        uint rc = WfpNative.FwpmProviderDeleteByKey0(_engine, ref key);
        if (rc != 0 && !IsNotFound(rc))
            WfpNative.Check(rc, "FwpmProviderDeleteByKey0");
    }

    public void EnsureSubLayer()
    {
        var sub = default(FWPM_SUBLAYER0);
        sub.subLayerKey = SubLayerKey;
        sub.flags = Wfp.SubLayerFlagPersistent;
        sub.providerKey = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
        try
        {
            Marshal.StructureToPtr(ProviderKey, sub.providerKey, false);
            IntPtr namePtr = Marshal.StringToHGlobalUni(SubLayerName);
            try
            {
                sub.displayData.name = namePtr;
                sub.weight = 15; // between typical WF/AV weights; our sublayer is low-priority
                uint rc = WfpNative.FwpmSubLayerAdd0(_engine, ref sub, IntPtr.Zero);
                if (rc != 0 && !IsAlreadyExists(rc))
                    WfpNative.Check(rc, "FwpmSubLayerAdd0");
            }
            finally
            {
                Marshal.FreeHGlobal(namePtr);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(sub.providerKey);
        }
    }

    public void RemoveSubLayer()
    {
        var key = SubLayerKey;
        uint rc = WfpNative.FwpmSubLayerDeleteByKey0(_engine, ref key);
        if (rc != 0 && !IsNotFound(rc))
            WfpNative.Check(rc, "FwpmSubLayerDeleteByKey0");
    }

    // ---- Filters -------------------------------------------------------------

    /// <summary>Add a PERMIT filter for one executable, matched by ALE_APP_ID, on the given layer.</summary>
    public void AddPermitFilter(Guid layerKey, string exePath, ulong weight)
    {
        // Resolve the app id blob from the file path.
        uint rcAppId = WfpNative.FwpmGetAppIdFromFileName0(exePath, out IntPtr appId);
        WfpNative.Check(rcAppId, $"FwpmGetAppIdFromFileName0({exePath})");
        try
        {
            var filter = default(FWPM_FILTER0);
            filter.filterKey = PermitFilterKey(layerKey, exePath);
            filter.flags = Wfp.FilterFlagPersistent;
            filter.providerKey = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
            IntPtr conditionsMem = IntPtr.Zero;
            IntPtr weightMem = IntPtr.Zero;
            IntPtr namePtr = Marshal.StringToHGlobalUni($"NetCat permit {System.IO.Path.GetFileName(exePath)}");
            try
            {
                Marshal.StructureToPtr(ProviderKey, filter.providerKey, false);
                filter.displayData.name = namePtr;
                filter.layerKey = layerKey;
                filter.subLayerKey = SubLayerKey;

                // condition: ALE_APP_ID == <appId blob>
                conditionsMem = Marshal.AllocHGlobal(Marshal.SizeOf<FWPM_FILTER_CONDITION0>());
                var cond = default(FWPM_FILTER_CONDITION0);
                cond.fieldKey = Wfp.CondAleAppId;
                cond.matchType = Wfp.FwpMatchEqual;
                cond.conditionValue.type = Wfp.FwpByteBlob;
                cond.conditionValue.byteBlob = appId;
                Marshal.StructureToPtr(cond, conditionsMem, false);
                filter.numFilterConditions = 1;
                filter.filterCondition = conditionsMem;

                // explicit weight (pointer to ulong)
                weightMem = Marshal.AllocHGlobal(8);
                Marshal.WriteInt64(weightMem, (long)weight);
                filter.weight.type = Wfp.FwpUint64;
                filter.weight.uint64 = weightMem;

                filter.action.type = Wfp.FwpActionPermit;

                uint rc = WfpNative.FwpmFilterAdd0(_engine, ref filter, IntPtr.Zero, out ulong id);
                if (rc == 0)
                    Console.WriteLine($"  [ok] permit filter added for {exePath} (id={id}, key={filter.filterKey})");
                else if (IsAlreadyExists(rc))
                    Console.WriteLine($"  [ok] permit filter already present for {exePath} (key={filter.filterKey})");
                else
                    WfpNative.Check(rc, $"FwpmFilterAdd0(permit {exePath})");
            }
            finally
            {
                if (conditionsMem != IntPtr.Zero) Marshal.FreeHGlobal(conditionsMem);
                if (weightMem != IntPtr.Zero) Marshal.FreeHGlobal(weightMem);
                Marshal.FreeHGlobal(namePtr);
                Marshal.FreeHGlobal(filter.providerKey);
            }
        }
        finally
        {
            // Free the app id blob allocated by FwpmGetAppIdFromFileName0.
            WfpNative.FwpmFreeMemory0(ref appId);
        }
    }

    /// <summary>Add the catch-all BLOCK filter (no conditions) on the given layer.</summary>
    public void AddBlockFilter(Guid layerKey, Guid filterKey, ulong weight)
    {
        var filter = default(FWPM_FILTER0);
        filter.filterKey = filterKey;
        filter.flags = Wfp.FilterFlagPersistent;
        filter.providerKey = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
        IntPtr weightMem = IntPtr.Zero;
        IntPtr namePtr = Marshal.StringToHGlobalUni("NetCat block-all");
        try
        {
            Marshal.StructureToPtr(ProviderKey, filter.providerKey, false);
            filter.displayData.name = namePtr;
            filter.layerKey = layerKey;
            filter.subLayerKey = SubLayerKey;
            filter.numFilterConditions = 0;
            filter.filterCondition = IntPtr.Zero;

            weightMem = Marshal.AllocHGlobal(8);
            Marshal.WriteInt64(weightMem, (long)weight);
            filter.weight.type = Wfp.FwpUint64;
            filter.weight.uint64 = weightMem;

            filter.action.type = Wfp.FwpActionBlock;

            uint rc = WfpNative.FwpmFilterAdd0(_engine, ref filter, IntPtr.Zero, out ulong id);
            if (rc == 0)
                Console.WriteLine($"  [ok] block filter added on layer {layerKey} (id={id})");
            else if (IsAlreadyExists(rc))
                Console.WriteLine($"  [ok] block filter already present on layer {layerKey}");
            else
                WfpNative.Check(rc, $"FwpmFilterAdd0(block {layerKey})");
        }
        finally
        {
            if (weightMem != IntPtr.Zero) Marshal.FreeHGlobal(weightMem);
            Marshal.FreeHGlobal(namePtr);
            Marshal.FreeHGlobal(filter.providerKey);
        }
    }

    /// <summary>Delete a filter by its key (works even after a process restart, since keys are deterministic).</summary>
    public void RemoveFilterByKey(Guid key)
    {
        uint rc = WfpNative.FwpmFilterDeleteByKey0(_engine, ref key);
        if (rc != 0 && !IsNotFound(rc))
            WfpNative.Check(rc, $"FwpmFilterDeleteByKey0({key})");
    }

    // ---- State inspection (used by the status mode) ------------------------------

    /// <summary>Which NetCat WFP objects currently exist. IsClean == true means no NetCat leftovers.</summary>
    public sealed record WfpState
    {
        public bool Provider { get; init; }
        public bool SubLayer { get; init; }
        public bool BlockV4 { get; init; }
        public bool BlockV6 { get; init; }
        // Flags read from the live engine via Fwpm*GetByKey0 (null when the object is absent).
        public uint? ProviderFlags { get; init; }
        public uint? SubLayerFlags { get; init; }
        public uint? BlockV4Flags { get; init; }
        public uint? BlockV6Flags { get; init; }
        public List<string> LeftoverPermitFilters { get; init; } = new();
        public bool IsClean => !Provider && !SubLayer && !BlockV4 && !BlockV6 && LeftoverPermitFilters.Count == 0;
    }

    private delegate uint GetByKeyDelegate(IntPtr engine, ref Guid key, out IntPtr obj);

    /// <summary>
    /// Probe a WFP object by key. Returns whether it exists and — when it does — its raw
    /// flags read from the structure WFP returned. The `flags` field sits at offset 32 in
    /// FWPM_PROVIDER0, FWPM_SUBLAYER0 and FWPM_FILTER0 alike, so one read covers all three.
    /// These flags come from the live engine via Fwpm*GetByKey0 — NOT from the registry.
    /// Frees the object WFP allocated.
    /// </summary>
    private (bool exists, uint? flags) ProbeByKey(GetByKeyDelegate getFn, Guid key)
    {
        uint rc = getFn(_engine, ref key, out IntPtr obj);
        bool exists = rc == 0;
        uint? flags = null;
        if (obj != IntPtr.Zero)
        {
            if (exists) flags = unchecked((uint)Marshal.ReadInt32(obj, 32));
            WfpNative.FwpmFreeMemory0(ref obj);
        }
        return (exists, flags);
    }

    /// <summary>
    /// Report which NetCat WFP objects exist. Provider / sublayer / block filters have
    /// deterministic keys and are always checked. Permit-filter keys are derived from the
    /// executable path, so those are only checked for the paths supplied here.
    /// </summary>
    public WfpState InspectState(IEnumerable<string>? permittedExePaths = null)
    {
        OpenEngine();
        try
        {
            var (provider, providerFlags) = ProbeByKey(WfpNative.FwpmProviderGetByKey0, ProviderKey);
            var (subLayer, subLayerFlags) = ProbeByKey(WfpNative.FwpmSubLayerGetByKey0, SubLayerKey);
            var (blockV4, blockV4Flags)   = ProbeByKey(WfpNative.FwpmFilterGetByKey0, BlockFilterKeyV4);
            var (blockV6, blockV6Flags)   = ProbeByKey(WfpNative.FwpmFilterGetByKey0, BlockFilterKeyV6);
            var state = new WfpState
            {
                Provider = provider,
                SubLayer = subLayer,
                BlockV4  = blockV4,
                BlockV6  = blockV6,
                ProviderFlags = providerFlags,
                SubLayerFlags = subLayerFlags,
                BlockV4Flags  = blockV4Flags,
                BlockV6Flags  = blockV6Flags,
            };
            if (permittedExePaths != null)
            {
                foreach (var exe in permittedExePaths)
                {
                    if (ProbeByKey(WfpNative.FwpmFilterGetByKey0, PermitFilterKey(Wfp.LayerAleAuthConnectV4, exe)).exists)
                        state.LeftoverPermitFilters.Add($"{exe} [V4]");
                    if (ProbeByKey(WfpNative.FwpmFilterGetByKey0, PermitFilterKey(Wfp.LayerAleAuthConnectV6, exe)).exists)
                        state.LeftoverPermitFilters.Add($"{exe} [V6]");
                }
            }
            return state;
        }
        finally
        {
            CloseEngine();
        }
    }

    // ---- High-level install / uninstall -------------------------------------

    /// <summary>Install the full policy: provider + sublayer + permit filters + block filters.</summary>
    public void Install(WfpPolicyOptions options)
    {
        OpenEngine();
        BeginTransaction();
        try
        {
            EnsureProvider();
            EnsureSubLayer();

            foreach (var exe in options.PermittedExePaths)
            {
                AddPermitFilter(Wfp.LayerAleAuthConnectV4, exe, options.PermitWeight);
                AddPermitFilter(Wfp.LayerAleAuthConnectV6, exe, options.PermitWeight);
            }

            AddBlockFilter(Wfp.LayerAleAuthConnectV4, BlockFilterKeyV4, options.BlockWeight);
            AddBlockFilter(Wfp.LayerAleAuthConnectV6, BlockFilterKeyV6, options.BlockWeight);

            CommitTransaction();
        }
        catch
        {
            AbortTransaction();
            throw;
        }
    }

    /// <summary>Remove everything NetCat created. Idempotent.</summary>
    public void Uninstall(WfpPolicyOptions options)
    {
        OpenEngine();
        BeginTransaction();
        try
        {
            // Remove permit filters first (they reference the app id, not the sublayer).
            foreach (var exe in options.PermittedExePaths)
            {
                RemoveFilterByKey(PermitFilterKey(Wfp.LayerAleAuthConnectV4, exe));
                RemoveFilterByKey(PermitFilterKey(Wfp.LayerAleAuthConnectV6, exe));
            }

            RemoveFilterByKey(BlockFilterKeyV4);
            RemoveFilterByKey(BlockFilterKeyV6);
            RemoveSubLayer();
            RemoveProvider();

            CommitTransaction();
        }
        catch
        {
            AbortTransaction();
            throw;
        }
    }

    // ---- Transactions --------------------------------------------------------

    private bool _inTransaction;

    private void BeginTransaction()
    {
        uint rc = WfpNative.FwpmTransactionBegin0(_engine, 0);
        WfpNative.Check(rc, "FwpmTransactionBegin0");
        _inTransaction = true;
    }

    private void CommitTransaction()
    {
        if (!_inTransaction) return;
        uint rc = WfpNative.FwpmTransactionCommit0(_engine);
        _inTransaction = false;
        WfpNative.Check(rc, "FwpmTransactionCommit0");
    }

    private void AbortTransaction()
    {
        if (!_inTransaction) return;
        uint rc = WfpNative.FwpmTransactionAbort0(_engine);
        _inTransaction = false;
        if (rc != 0) Console.Error.WriteLine($"[warn] FwpmTransactionAbort0 returned 0x{rc:X8}");
    }

    public void Dispose()
    {
        CloseEngine();
        GC.SuppressFinalize(this);
    }
}
