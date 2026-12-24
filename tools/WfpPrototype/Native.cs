using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WfpPrototype;

/// <summary>
/// Constants transcribed from the Windows SDK headers
/// (um\fwpmu.h, shared\fwpmtypes.h, shared\fwptypes.h, version 10.0.26100.0).
/// Every GUID below was verified against the header comment string.
/// </summary>
internal static class Wfp
{
    // ---- Layer GUIDs (FWPM_LAYER_ALE_AUTH_CONNECT_V4/V6) ----
    public static readonly Guid LayerAleAuthConnectV4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
    public static readonly Guid LayerAleAuthConnectV6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");

    // ---- Condition GUIDs ----
    public static readonly Guid CondAleAppId        = new("d78e1e87-8644-4ea5-9437-d809ecefc971");
    public static readonly Guid CondIpRemoteAddress = new("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
    public static readonly Guid CondIpProtocol      = new("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
    public static readonly Guid CondIpLocalAddress  = new("d9ee00de-c1ef-4617-bfe3-ffd8f5a08957");
    public static readonly Guid CondIpRemotePort    = new("c35a604d-d22b-4e1a-91b4-68f674ee674b");
    public static readonly Guid CondIpLocalPort     = new("0c1ba1af-5765-453f-af22-a8f791ac775b");

    // ---- Entity flags ----
    public const uint ProviderFlagPersistent       = 0x1;
    public const uint SubLayerFlagPersistent       = 0x1;
    public const uint FilterFlagPersistent         = 0x1;
    public const uint FilterFlagClearActionRight   = 0x8;

    // ---- FWP_DATA_TYPE ----
    public const uint FwpEmpty       = 0;
    public const uint FwpUint8       = 1;
    public const uint FwpUint16      = 2;
    public const uint FwpUint32      = 3;
    public const uint FwpUint64      = 4;
    public const uint FwpByteArray16 = 11;
    public const uint FwpByteBlob    = 12;

    // ---- FWP_MATCH_TYPE ----
    public const uint FwpMatchEqual        = 0;
    public const uint FwpMatchRange        = 5;
    public const uint FwpMatchFlagsAnySet  = 7;

    // ---- Actions (FWP_ACTION_FLAG_TERMINATING | BLOCK/PERMIT) ----
    public const uint FwpActionFlagTerminating = 0x1000;
    public const uint FwpActionBlock           = 0x1001;
    public const uint FwpActionPermit          = 0x1002;

    // ---- Misc ----
    public const uint RpcCAuthnDefault = 0xFFFFFFFF; // RPC_C_AUTHN_DEFAULT (rpcdce.h); 0 would be RPC_C_AUTHN_NONE
}

// =====================================================================================
//  Structures. All offsets are x64 layouts computed from the SDK headers.
//  Field offsets were derived from C alignment rules (see journal / analysis).
// =====================================================================================

/// <summary>FWP_BYTE_BLOB { UINT32 size; UINT8* data; } — 16 bytes.</summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWP_BYTE_BLOB
{
    [FieldOffset(0)]  public uint    size;
    [FieldOffset(8)]  public IntPtr  data;
}

/// <summary>FWPM_DISPLAY_DATA0 { wchar_t* name; wchar_t* description; } — 16 bytes.</summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWPM_DISPLAY_DATA0
{
    [FieldOffset(0)]  public IntPtr  name;
    [FieldOffset(8)]  public IntPtr  description;
}

/// <summary>
/// FWP_VALUE0 { FWP_DATA_TYPE type; union {...} } — 16 bytes.
/// The union holds pointers (8-byte aligned), so it starts at offset 8.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWP_VALUE0
{
    [FieldOffset(0)] public uint    type;
    // union members all share offset 8:
    [FieldOffset(8)] public byte    uint8;
    [FieldOffset(8)] public ushort  uint16;
    [FieldOffset(8)] public uint    uint32;
    [FieldOffset(8)] public IntPtr  uint64;        // pointer to ulong
    [FieldOffset(8)] public IntPtr  byteArray16;   // pointer
    [FieldOffset(8)] public IntPtr  byteBlob;      // pointer to FWP_BYTE_BLOB
    [FieldOffset(8)] public IntPtr  unicodeString; // pointer to wchar_t
}

/// <summary>FWPM_ACTION0 { FWP_ACTION_TYPE type; union { GUID filterType/calloutKey } } — 20 bytes.</summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWPM_ACTION0
{
    [FieldOffset(0)] public uint  type;
    [FieldOffset(4)] public Guid  actionValue; // filterType or calloutKey (16 bytes)
}

/// <summary>
/// FWPM_FILTER_CONDITION0 { GUID fieldKey; FWP_MATCH_TYPE matchType; FWP_CONDITION_VALUE0 conditionValue; } — 40 bytes.
/// FWP_CONDITION_VALUE0 has the same layout as FWP_VALUE0.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWPM_FILTER_CONDITION0
{
    [FieldOffset(0)]  public Guid        fieldKey;
    [FieldOffset(16)] public uint        matchType;
    [FieldOffset(24)] public FWP_VALUE0  conditionValue;
}

/// <summary>
/// FWPM_FILTER0 — 200 bytes on x64. Offsets derived from C alignment rules.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWPM_FILTER0
{
    [FieldOffset(0)]   public Guid               filterKey;
    [FieldOffset(16)]  public FWPM_DISPLAY_DATA0 displayData;
    [FieldOffset(32)]  public uint               flags;
    [FieldOffset(40)]  public IntPtr             providerKey;      // GUID*
    [FieldOffset(48)]  public FWP_BYTE_BLOB      providerData;
    [FieldOffset(64)]  public Guid               layerKey;
    [FieldOffset(80)]  public Guid               subLayerKey;
    [FieldOffset(96)]  public FWP_VALUE0         weight;
    [FieldOffset(112)] public uint               numFilterConditions;
    [FieldOffset(120)] public IntPtr             filterCondition;  // FWPM_FILTER_CONDITION0*
    [FieldOffset(128)] public FWPM_ACTION0       action;
    [FieldOffset(152)] public Guid               providerContextKey; // union (16 bytes), unused here
    [FieldOffset(168)] public IntPtr             reserved;         // GUID*
    [FieldOffset(176)] public ulong              filterId;         // out
    [FieldOffset(184)] public FWP_VALUE0         effectiveWeight;  // out
}

/// <summary>FWPM_PROVIDER0 — 64 bytes on x64.</summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWPM_PROVIDER0
{
    [FieldOffset(0)]  public Guid              providerKey;
    [FieldOffset(16)] public FWPM_DISPLAY_DATA0 displayData;
    [FieldOffset(32)] public uint              flags;
    [FieldOffset(40)] public FWP_BYTE_BLOB     providerData;
    [FieldOffset(56)] public IntPtr            serviceName;   // wchar_t*
}

/// <summary>FWPM_SUBLAYER0 — 72 bytes on x64 (weight at 64, padded to 72).</summary>
[StructLayout(LayoutKind.Explicit)]
public struct FWPM_SUBLAYER0
{
    [FieldOffset(0)]  public Guid              subLayerKey;
    [FieldOffset(16)] public FWPM_DISPLAY_DATA0 displayData;
    [FieldOffset(32)] public uint              flags;
    [FieldOffset(40)] public IntPtr            providerKey;  // GUID*
    [FieldOffset(48)] public FWP_BYTE_BLOB     providerData;
    [FieldOffset(64)] public ushort            weight;
    [FieldOffset(71)] public byte              _padToEnd;    // forces size to 72
}

/// <summary>All Fwpm* entry points, from Fwpuclnt.dll.</summary>
internal static class WfpNative
{
    private const string Dll = "Fwpuclnt.dll";

    [DllImport(Dll, CharSet = CharSet.Unicode)]
    public static extern uint FwpmEngineOpen0(
        string? serverName, uint authnService, IntPtr authIdentity, IntPtr session, out IntPtr engineHandle);

    [DllImport(Dll)]
    public static extern uint FwpmEngineClose0(IntPtr engineHandle);

    [DllImport(Dll)]
    public static extern uint FwpmProviderAdd0(IntPtr engineHandle, ref FWPM_PROVIDER0 provider, IntPtr sd);

    [DllImport(Dll)]
    public static extern uint FwpmProviderDeleteByKey0(IntPtr engineHandle, ref Guid key);

    [DllImport(Dll)]
    public static extern uint FwpmSubLayerAdd0(IntPtr engineHandle, ref FWPM_SUBLAYER0 subLayer, IntPtr sd);

    [DllImport(Dll)]
    public static extern uint FwpmSubLayerDeleteByKey0(IntPtr engineHandle, ref Guid key);

    [DllImport(Dll)]
    public static extern uint FwpmFilterAdd0(
        IntPtr engineHandle, ref FWPM_FILTER0 filter, IntPtr sd, out ulong id);

    [DllImport(Dll)]
    public static extern uint FwpmFilterDeleteById0(IntPtr engineHandle, ulong id);

    [DllImport(Dll)]
    public static extern uint FwpmFilterDeleteByKey0(IntPtr engineHandle, ref Guid key);

    // Get-by-key: returns the object if it exists, an FWP_E_*_NOT_FOUND code otherwise.
    // The returned object is allocated by WFP and must be released with FwpmFreeMemory0.
    // Used by the status mode to verify the firewall is clean after tests.
    [DllImport(Dll)]
    public static extern uint FwpmProviderGetByKey0(IntPtr engineHandle, ref Guid key, out IntPtr provider);

    [DllImport(Dll)]
    public static extern uint FwpmSubLayerGetByKey0(IntPtr engineHandle, ref Guid key, out IntPtr subLayer);

    [DllImport(Dll)]
    public static extern uint FwpmFilterGetByKey0(IntPtr engineHandle, ref Guid key, out IntPtr filter);

    [DllImport(Dll, CharSet = CharSet.Unicode)]
    public static extern uint FwpmGetAppIdFromFileName0(string fileName, out IntPtr appId);

    [DllImport(Dll)]
    public static extern void FwpmFreeMemory0(ref IntPtr p);

    [DllImport(Dll)]
    public static extern uint FwpmTransactionBegin0(IntPtr engineHandle, uint flags);

    [DllImport(Dll)]
    public static extern uint FwpmTransactionCommit0(IntPtr engineHandle);

    [DllImport(Dll)]
    public static extern uint FwpmTransactionAbort0(IntPtr engineHandle);

    /// <summary>Throw a readable exception when a Fwpm* call returns non-zero.</summary>
    public static void Check(uint code, string operation)
    {
        if (code == 0) return;
        // WFP error codes are Win32 error codes in the common case.
        string detail;
        try
        {
            detail = new Win32Exception(unchecked((int)code)).Message;
        }
        catch
        {
            detail = "unknown error";
        }
        throw new WfpException($"{operation} failed: 0x{code:X8} ({detail})");
    }
}

public sealed class WfpException : Exception
{
    public WfpException(string message) : base(message) { }
}