using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioBridge.Audio.Interop;

namespace AudioBridge.Audio;

/// <summary>One audio session on an endpoint, as far as AudioBridge cares.</summary>
public sealed record AudioSessionInfo(string SessionId, int ProcessId, string ProcessName, string DisplayName)
{
    public string Describe() => $"{DisplayName} (pid {ProcessId}, {ProcessName})";
}

/// <summary>
/// Pure decision logic for which *newly appeared* sessions should be muted while the
/// bridge is active. Kept separate from COM so it is fully unit-testable.
///
/// Windows itself may play the incoming A2DP stream on the default endpoint. AudioBridge
/// renders its own processed copy, so the raw Windows playback would be heard twice.
/// To avoid muting user applications by accident, only sessions that look like system /
/// Bluetooth audio are suppressed; anything else is reported for diagnostics instead.
/// </summary>
public static class SuppressionPolicy
{
    private static readonly string[] SystemProcessHints =
    {
        "bluetooth", "bth", "a2dp", "audiosrv", "svchost", "system", "idle",
        "localservice", "networkservice", "audiodg",
    };

    /// <summary>Selects sessions present in <paramref name="after"/> but not in <paramref name="before"/>.</summary>
    public static IReadOnlyList<AudioSessionInfo> SelectNew(
        IReadOnlyList<AudioSessionInfo> before,
        IReadOnlyList<AudioSessionInfo> after)
    {
        return after
            .Where(a => !before.Any(b =>
                string.Equals(b.SessionId, a.SessionId, StringComparison.OrdinalIgnoreCase) ||
                (b.ProcessId == a.ProcessId &&
                 string.Equals(b.DisplayName, a.DisplayName, StringComparison.OrdinalIgnoreCase))))
            .ToList();
    }

    /// <summary>True when the session looks like system/Bluetooth audio rather than a user app.</summary>
    public static bool ShouldSuppress(AudioSessionInfo session)
    {
        var display = session.DisplayName?.ToLowerInvariant() ?? string.Empty;
        if (display.Contains("bluetooth") || display.Contains("a2dp")) return true;

        // System Idle / System processes host kernel-side audio rendering.
        if (session.ProcessId is 0 or 4) return true;

        var process = session.ProcessName?.ToLowerInvariant() ?? string.Empty;
        return SystemProcessHints.Any(h => process.Contains(h, StringComparison.Ordinal));
    }
}

/// <summary>
/// Best-effort suppression of Windows' own playback of the A2DP stream: snapshots the
/// sessions of the default render endpoint around the moment the bridge connection opens,
/// mutes (and remembers) sessions that newly appeared and match <see cref="SuppressionPolicy"/>,
/// and restores them when the bridge disconnects. Every step is logged; failures degrade
/// gracefully (the user can still disable this in settings and hear Windows' raw routing).
/// </summary>
public sealed class AutoPlaybackSuppressor : IDisposable
{
    private readonly List<MutedSession> _muted = new();
    private readonly object _sync = new();
    private bool _disposed;

    public event Action<string>? StatusMessage;

    /// <summary>Captures the current session list of <paramref name="device"/> (best effort).</summary>
    public IReadOnlyList<AudioSessionInfo> SnapshotSessions(IMMDevice device)
    {
        var result = new List<AudioSessionInfo>();
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? enumerator = null;

        try
        {
            var managerGuid = CoreAudioConstants.IID_IAudioSessionManager2;
            device.Activate(ref managerGuid, CoreAudioConstants.ClsCtxInprocServer, IntPtr.Zero, out var managerObject);
            manager = (IAudioSessionManager2)managerObject;

            Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out enumerator));
            Marshal.ThrowExceptionForHR(enumerator.GetCount(out var count));

            for (var i = 0; i < count; i++)
            {
                if (HResults.Failed(enumerator.GetSession(i, out var control))) continue;
                try
                {
                    string sessionId = string.Empty;
                    string displayName = string.Empty;
                    var processId = 0;

                    if (control is IAudioSessionControl2 control2)
                    {
                        control2.GetSessionIdentifier(out sessionId);
                        control2.GetProcessId(out processId);
                    }

                    control.GetDisplayName(out displayName);

                    result.Add(new AudioSessionInfo(
                        sessionId is { Length: > 0 } ? sessionId : $"session-{i}",
                        processId,
                        GetProcessName(processId),
                        displayName ?? string.Empty));
                }
                catch
                {
                    // Skip unreadable sessions.
                }
                finally
                {
                    Marshal.ReleaseComObject(control);
                }
            }
        }
        catch
        {
            // Session enumeration is best effort; an empty snapshot only means "no suppression".
        }
        finally
        {
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
            if (manager is not null) Marshal.ReleaseComObject(manager);
        }

        return result;
    }

    /// <summary>
    /// Compares the snapshot taken before the bridge connection opened with the current
    /// session list and mutes new system-looking sessions.
    /// </summary>
    public void SuppressNewSessions(IMMDevice device, IReadOnlyList<AudioSessionInfo> before)
    {
        var after = SnapshotSessions(device);
        var candidates = SuppressionPolicy.SelectNew(before, after);

        foreach (var candidate in candidates)
        {
            if (!SuppressionPolicy.ShouldSuppress(candidate))
            {
                StatusMessage?.Invoke(
                    $"A new audio session appeared after connecting: {candidate.Describe()}. " +
                    "It was not muted (policy: system/Bluetooth sessions only).");
                continue;
            }

            if (TryMute(device, candidate, out var muted))
            {
                lock (_sync) _muted.Add(muted);
                StatusMessage?.Invoke($"Muted Windows' own playback session {candidate.Describe()} to avoid double audio.");
            }
        }
    }

    private bool TryMute(IMMDevice device, AudioSessionInfo candidate, out MutedSession muted)
    {
        muted = null!;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? enumerator = null;

        try
        {
            var managerGuid = CoreAudioConstants.IID_IAudioSessionManager2;
            device.Activate(ref managerGuid, CoreAudioConstants.ClsCtxInprocServer, IntPtr.Zero, out var managerObject);
            manager = (IAudioSessionManager2)managerObject;
            Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out enumerator));
            Marshal.ThrowExceptionForHR(enumerator.GetCount(out var count));

            for (var i = 0; i < count; i++)
            {
                if (HResults.Failed(enumerator.GetSession(i, out var control))) continue;
                try
                {
                    if (control is not IAudioSessionControl2 control2) continue;
                    control2.GetSessionIdentifier(out var sessionId);
                    if (!string.Equals(sessionId, candidate.SessionId, StringComparison.OrdinalIgnoreCase)) continue;

                    if (control is not ISimpleAudioVolume volume) continue;

                    volume.GetMasterVolume(out var oldVolume);
                    volume.GetMute(out var oldMute);

                    var context = Guid.Empty;
                    if (HResults.Failed(volume.SetMute(true, ref context))) continue;

                    muted = new MutedSession(control2, volume, oldVolume, oldMute);
                    return true;
                }
                catch
                {
                    // Try the next session.
                }
                finally
                {
                    Marshal.ReleaseComObject(control);
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
            if (manager is not null) Marshal.ReleaseComObject(manager);
        }
    }

    /// <summary>Unmutes everything this suppressor muted and restores previous volumes.</summary>
    public void RestoreAll()
    {
        List<MutedSession> sessions;
        lock (_sync)
        {
            sessions = new List<MutedSession>(_muted);
            _muted.Clear();
        }

        foreach (var session in sessions)
        {
            try
            {
                var context = Guid.Empty;
                session.Volume.SetMute(session.OriginalMute, ref context);
                session.Volume.SetMasterVolume(session.OriginalVolume, ref context);
            }
            catch
            {
                // Session vanished on its own; nothing to restore.
            }
            finally
            {
                try
                {
                    Marshal.ReleaseComObject(session.Control);
                    Marshal.ReleaseComObject(session.Volume);
                }
                catch
                {
                    // Already released.
                }
            }
        }
    }

    private static string GetProcessName(int processId)
    {
        try
        {
            if (processId <= 0) return "system";
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch
        {
            return processId == 0 ? "system" : "unknown";
        }
    }

    private sealed record MutedSession(IAudioSessionControl2 Control, ISimpleAudioVolume Volume, float OriginalVolume, bool OriginalMute);

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        RestoreAll();
        GC.SuppressFinalize(this);
    }
}