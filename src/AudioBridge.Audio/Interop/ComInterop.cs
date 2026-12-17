using System.Runtime.InteropServices;

namespace AudioBridge.Audio.Interop;

//
// Core Audio COM interop for AudioBridge.
//
// Design rule: raw CoCreateInstance + interface QI only - never [ComImport] classes.
// On some Windows 11 builds, runtime activation of [ComImport] classes
// (new MMDeviceEnumeratorComObject()) fails with InvalidCastException; the raw path
// below is the most standard COM usage and works everywhere.
//
// Every GUID and vtable order in this file was verified against the Windows SDK IDL
// (microsoft/win32metadata recompiled headers, ReactOS, mingw-w64) and NAudio's own
// declarations. Do not "fix" these values from memory - several lookalike GUIDs
// circulate on the internet in malformed or wrong form.
//

/// <summary>Managed view of the native WAVEFORMATEX header.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct WaveFormatEx
{
    public ushort FormatTag;   // 1 = PCM, 3 = IEEE float
    public ushort Channels;
    public uint SamplesPerSec;
    public uint AvgBytesPerSec;
    public ushort BlockAlign;
    public ushort BitsPerSample;
    public ushort Size;        // cbSize (extension data)
}

/// <summary>PROPERTYKEY (propsys.h).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct PropertyKey
{
    public Guid FmtId;
    public uint Pid;
}

/// <summary>
/// PROPVARIANT layout: VARTYPE + 3 reserved WORDs, then the 8-byte union.
/// Only VT_LPWSTR (31) is read here (device friendly names); strings are owned by
/// the property store and must not be freed.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct PropVariant
{
    public ushort VT;
    public ushort WReserved1;
    public ushort WReserved2;
    public ushort WReserved3;
    public long Union; // first 8 bytes of the union
}

internal static class HResults
{
    public static bool Succeeded(int hr) => hr >= 0;
    public static bool Failed(int hr) => hr < 0;
}

internal static class NativeMethods
{
    [DllImport("ole32.dll")]
    public static extern void CoTaskMemFree(IntPtr pointer);
}

/// <summary>
/// Creates the system MMDeviceEnumerator via CoCreateInstance (see the design note
/// at the top of this file) and activates device services.
/// </summary>
internal static class NativeCom
{
    private static readonly Guid CLSID_MMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IID_IMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext,
        ref Guid riid, out IntPtr ppv);

    public static IMMDeviceEnumerator CreateMMDeviceEnumerator()
    {
        var clsid = CLSID_MMDeviceEnumerator;
        var iid = IID_IMMDeviceEnumerator;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out var pointer));
        try
        {
            return (IMMDeviceEnumerator)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>Activates a service interface on a device (throws on failure).</summary>
    public static T Activate<T>(IMMDevice device, Guid iid) where T : class
    {
        var guid = iid;
        device.Activate(ref guid, CoreAudioConstants.ClsCtxInprocServer, IntPtr.Zero, out var obj);
        return (T)obj;
    }
}

/// <summary>Reads and normalizes WAVEFORMATEX blocks returned by GetMixFormat.</summary>
internal static class WaveFormatInterop
{
    private static readonly Guid SubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid SubtypeFloat = new("00000003-0000-0010-8000-00aa00389b71");

    /// <summary>
    /// Reads the WAVEFORMATEX at <paramref name="pointer"/> and resolves WAVE_FORMAT_EXTENSIBLE
    /// (0xFFFE) formats to plain PCM/float tags using the KSDATAFORMAT subtype GUID (offset 24).
    /// The caller remains responsible for freeing the original pointer.
    /// </summary>
    public static WaveFormatEx ReadNormalized(IntPtr pointer)
    {
        var header = Marshal.PtrToStructure<WaveFormatEx>(pointer);
        if (header.FormatTag == 0xFFFE && header.Size >= 22)
        {
            var subtypeBytes = new byte[16];
            Marshal.Copy(IntPtr.Add(pointer, 24), subtypeBytes, 0, 16);
            var subtype = new Guid(subtypeBytes);
            if (subtype == SubtypeFloat) header.FormatTag = 3;
            else if (subtype == SubtypePcm) header.FormatTag = 1;
        }

        // Normalize to a plain 18-byte WAVEFORMATEX: the extensible extension data does
        // not travel with the struct, and passing a cbSize without the matching bytes
        // makes WASAPI Initialize fail with E_INVALIDARG.
        header.Size = 0;
        return header;
    }
}

/// <summary>
/// IMMDevice (public: it appears in AudioBridge's public API surface).
/// Vtable verified against mmdeviceapi.idl: Activate, OpenPropertyStore, GetId, GetState.
/// </summary>
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMDevice
{
    void Activate([In] ref Guid iid, [In] uint clsCtx, IntPtr activationParams,
        [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);

    void OpenPropertyStore(uint accessMode, out IPropertyStore propertyStore);

    [PreserveSig]
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

    [PreserveSig]
    int GetState(out uint state);
}

/// <summary>
/// IMMDeviceEnumerator. Vtable verified against mmdeviceapi.idl:
/// EnumAudioEndpoints, GetDefaultAudioEndpoint, GetDevice,
/// RegisterEndpointNotificationCallback, UnregisterEndpointNotificationCallback.
/// </summary>
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig]
    int EnumAudioEndpoints(uint dataFlow, uint stateMask, out IMMDeviceCollection devices);

    [PreserveSig]
    int GetDefaultAudioEndpoint(uint dataFlow, uint role, out IMMDevice endpoint);

    [PreserveSig]
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

    [PreserveSig]
    int RegisterEndpointNotificationCallback(IntPtr client);

    [PreserveSig]
    int UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig]
    int GetCount(out uint count);

    [PreserveSig]
    int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IPropertyStore
{
    [PreserveSig]
    int GetCount(out uint count);

    [PreserveSig]
    int GetAt(uint index, out PropertyKey key);

    [PreserveSig]
    int GetValue(ref PropertyKey key, out PropVariant value);

    [PreserveSig]
    int SetValue(ref PropertyKey key, ref PropVariant value);

    [PreserveSig]
    int Commit();
}

/// <summary>
/// IAudioClient. Vtable order verified against the Windows SDK IDL: Initialize,
/// GetBufferSize, GetStreamLatency, GetCurrentPadding, IsFormatSupported, GetMixFormat,
/// GetDevicePeriod, Start, Stop, Reset, SetEventHandle, GetService.
/// </summary>
[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    [PreserveSig]
    int Initialize(uint shareMode, uint streamFlags, long bufferDuration, long periodicity,
        ref WaveFormatEx format, ref Guid sessionGuid);

    [PreserveSig]
    int GetBufferSize(out uint numBufferFrames);

    [PreserveSig]
    int GetStreamLatency(out long latency);

    [PreserveSig]
    int GetCurrentPadding(out uint numPaddingFrames);

    [PreserveSig]
    int IsFormatSupported(uint shareMode, ref WaveFormatEx format, IntPtr closestMatch);

    [PreserveSig]
    int GetMixFormat(out IntPtr deviceFormat);

    [PreserveSig]
    int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);

    [PreserveSig]
    int Start();

    [PreserveSig]
    int Stop();

    [PreserveSig]
    int Reset();

    [PreserveSig]
    int SetEventHandle(IntPtr handle);

    [PreserveSig]
    int GetService(ref Guid serviceInterfaceId, out IntPtr service);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioRenderClient
{
    [PreserveSig]
    int GetBuffer(uint numFramesRequested, out IntPtr dataBufferPointer);

    [PreserveSig]
    int ReleaseBuffer(uint numFramesWritten, uint flags);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureClient
{
    [PreserveSig]
    int GetBuffer(out IntPtr dataBuffer, out uint numFramesAvailable, out uint bufferFlags,
        out ulong devicePosition, out ulong qpcPosition);

    [PreserveSig]
    int ReleaseBuffer(uint numFramesWritten);

    [PreserveSig]
    int GetNextPacketSize(out uint numFramesInNextPacket);
}

/// <summary>
/// IAudioEndpointVolume (endpoint/master volume). Vtable verified against NAudio's
/// declaration: Register/UnregisterControlChangeNotify, GetChannelCount,
/// SetMasterVolumeLevel(+Scalar), GetMasterVolumeLevel(+Scalar), per-channel methods,
/// SetMute, GetMute, step/hardware/range methods.
/// </summary>
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig]
    int RegisterControlChangeNotify(IntPtr notify);

    [PreserveSig]
    int UnregisterControlChangeNotify(IntPtr notify);

    [PreserveSig]
    int GetChannelCount(out int channelCount);

    [PreserveSig]
    int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);

    [PreserveSig]
    int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);

    [PreserveSig]
    int GetMasterVolumeLevel(out float levelDb);

    [PreserveSig]
    int GetMasterVolumeLevelScalar(out float level);

    [PreserveSig]
    int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);

    [PreserveSig]
    int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);

    [PreserveSig]
    int GetChannelVolumeLevel(uint channel, out float levelDb);

    [PreserveSig]
    int GetChannelVolumeLevelScalar(uint channel, out float level);

    [PreserveSig]
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);

    [PreserveSig]
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);

    [PreserveSig]
    int GetVolumeStepInfo(out uint step, out uint stepCount);

    [PreserveSig]
    int VolumeStepUp(ref Guid eventContext);

    [PreserveSig]
    int VolumeStepDown(ref Guid eventContext);

    [PreserveSig]
    int QueryHardwareSupport(out uint mask);

    [PreserveSig]
    int GetVolumeRange(out float mindB, out float maxdB, out float incrementdB);
}

internal static class CoreAudioConstants
{
    public const uint ShareModeShared = 0;
    public const uint StreamFlagsNone = 0;
    public const uint ClsCtxInprocServer = 1;
    public const uint DataFlowRender = 0;   // EDataFlow.eRender
    public const uint DataFlowCapture = 1;  // EDataFlow.eCapture
    public const uint RoleMultimedia = 0;   // ERole.eMultimedia
    public const uint DeviceStateActive = 1;
    public const uint StgmRead = 0;

    public static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    public static readonly Guid IID_IAudioRenderClient = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
    public static readonly Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    public static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    public static readonly Guid IID_IAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
}