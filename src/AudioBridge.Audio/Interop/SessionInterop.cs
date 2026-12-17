using System.Runtime.InteropServices;

namespace AudioBridge.Audio.Interop;

//
// Core Audio session interfaces used to enumerate endpoint audio sessions and control
// per-session volume/mute (ISimpleAudioVolume).
//
// Every GUID and vtable order below was verified against the Windows SDK IDL as
// recompiled by Microsoft (win32metadata), mingw-w64 headers, windows-rs metadata and
// NAudio's own interop declarations. Do not "fix" these from memory - several lookalike
// GUIDs circulate on the internet in malformed or wrong form.
//

/// <summary>
/// IAudioSessionManager (base of IAudioSessionManager2).
/// Vtable: GetAudioSessionControl, GetSimpleAudioVolume.
/// </summary>
[ComImport, Guid("BFA971F1-4D5E-40BB-935E-967039BFBEE4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager
{
    [PreserveSig]
    int GetAudioSessionControl(ref Guid sessionId, uint streamFlags, out IAudioSessionControl sessionControl);

    [PreserveSig]
    int GetSimpleAudioVolume(ref Guid sessionId, uint streamFlags, out ISimpleAudioVolume audioVolume);
}

/// <summary>
/// IAudioSessionManager2 (extends IAudioSessionManager; obtained via IMMDevice::Activate).
/// Vtable after the base methods: GetSessionEnumerator, RegisterSessionNotification,
/// UnregisterSessionNotification, RegisterDuckNotification, UnregisterDuckNotification.
/// </summary>
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2 : IAudioSessionManager
{
    [PreserveSig]
    int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnumerator);

    [PreserveSig]
    int RegisterSessionNotification(IntPtr sessionNotification);

    [PreserveSig]
    int UnregisterSessionNotification(IntPtr sessionNotification);

    [PreserveSig]
    int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);

    [PreserveSig]
    int UnregisterDuckNotification(IntPtr duckNotification);
}

/// <summary>IAudioSessionEnumerator: GetCount, GetSession.</summary>
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig]
    int GetCount(out int sessionCount);

    [PreserveSig]
    int GetSession(int index, out IAudioSessionControl session);
}

/// <summary>
/// IAudioSessionControl.
/// Vtable: GetState, GetDisplayName, SetDisplayName, GetIconPath, SetIconPath,
/// GetGroupingParam, SetGroupingParam, RegisterAudioSessionNotification,
/// UnregisterAudioSessionNotification.
/// </summary>
[ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl
{
    [PreserveSig]
    int GetState(out int state);

    [PreserveSig]
    int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);

    [PreserveSig]
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);

    [PreserveSig]
    int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);

    [PreserveSig]
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);

    [PreserveSig]
    int GetGroupingParam(out Guid groupingId);

    [PreserveSig]
    int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);

    [PreserveSig]
    int RegisterAudioSessionNotification(IntPtr notifications);

    [PreserveSig]
    int UnregisterAudioSessionNotification(IntPtr notifications);
}

/// <summary>
/// IAudioSessionControl2 (extends IAudioSessionControl).
/// New vtable slots: GetSessionIdentifier, GetSessionInstanceIdentifier, GetProcessId,
/// IsSystemSoundsSession (no arguments), SetDuckingPreference.
/// </summary>
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2 : IAudioSessionControl
{
    [PreserveSig]
    int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionId);

    [PreserveSig]
    int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string instanceId);

    [PreserveSig]
    int GetProcessId(out int processId);

    [PreserveSig]
    int IsSystemSoundsSession();

    [PreserveSig]
    int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
}

/// <summary>
/// ISimpleAudioVolume - per-session master volume and mute, queried from the session
/// control object. IID verified against NAudio's interop declaration and Microsoft docs.
/// Vtable: SetMasterVolume, GetMasterVolume, SetMute, GetMute.
/// </summary>
[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig]
    int SetMasterVolume(float level, ref Guid eventContext);

    [PreserveSig]
    int GetMasterVolume(out float level);

    [PreserveSig]
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);

    [PreserveSig]
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}