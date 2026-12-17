using AudioBridge.Audio.Interop;

namespace AudioBridge.Audio;

/// <summary>
/// Reads and writes the Windows endpoint (master) volume of a render device through
/// IAudioEndpointVolume. This is the real "Windows volume" for the selected output -
/// the same value the system slider and hardware buttons control.
/// </summary>
public sealed class EndpointVolumeControl
{
    public double GetVolume(IMMDevice device)
    {
        try
        {
            var volume = NativeCom.Activate<IAudioEndpointVolume>(device, CoreAudioConstants.IID_IAudioEndpointVolume);
            if (HResults.Succeeded(volume.GetMasterVolumeLevelScalar(out var level)))
                return level;
        }
        catch
        {
            // Device may be gone.
        }

        return 1.0;
    }

    public void SetVolume(IMMDevice device, double level)
    {
        try
        {
            var volume = NativeCom.Activate<IAudioEndpointVolume>(device, CoreAudioConstants.IID_IAudioEndpointVolume);
            var context = Guid.Empty;
            volume.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0.0, 1.0), ref context);
        }
        catch
        {
            // Device may be gone; the engine will fall back and retry.
        }
    }

    public bool GetMute(IMMDevice device)
    {
        try
        {
            var volume = NativeCom.Activate<IAudioEndpointVolume>(device, CoreAudioConstants.IID_IAudioEndpointVolume);
            if (HResults.Succeeded(volume.GetMute(out var mute))) return mute;
        }
        catch
        {
            // Ignore.
        }

        return false;
    }

    public void SetMute(IMMDevice device, bool mute)
    {
        try
        {
            var volume = NativeCom.Activate<IAudioEndpointVolume>(device, CoreAudioConstants.IID_IAudioEndpointVolume);
            var context = Guid.Empty;
            volume.SetMute(mute, ref context);
        }
        catch
        {
            // Ignored; non-critical.
        }
    }
}