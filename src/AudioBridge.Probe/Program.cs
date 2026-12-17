using System.Runtime.InteropServices;
using System.Text;
using AudioBridge.Audio;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;

namespace AudioBridge.Probe;

/// <summary>
/// AudioBridge feasibility probe.
///
/// Verifies on real hardware whether:
///   1. The public Windows.Media.Audio.AudioPlaybackConnection API can enable the
///      Bluetooth A2DP sink for a paired phone (no companion app on the phone).
///   2. Where the received audio surfaces (the "... A2DP SNK" capture endpoint).
///   3. Whether the phone's PCM can be captured and measured.
///
/// This is a diagnostic tool, not the product. It performs no audio processing.
/// </summary>
internal static class Program
{
    [STAThread]
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("=== AudioBridge feasibility probe ===");
        Console.WriteLine($"OS           : {RuntimeInformation.OSDescription}");
        Console.WriteLine();

        // Diagnostic mode: list audio sessions on the default render endpoint.
        // Usage: AudioBridge.Probe --sessions [seconds]   (PLAY MUSIC ON THE PHONE)
        if (args.Length > 0 && args[0].Equals("--sessions", StringComparison.OrdinalIgnoreCase))
        {
            var seconds = args.Length > 1 && int.TryParse(args[1], out var parsed) ? parsed : 30;
            using var reg = new OutputDeviceRegistry();
            var suppressor = new AutoPlaybackSuppressor();
            var device = reg.AcquireDevice(null);
            if (device is null)
            {
                Console.WriteLine("No default render device found.");
                return 7;
            }

            Console.WriteLine($"Scanning sessions on '{OutputDeviceRegistry.GetFriendlyName(device)}' for {seconds}s.");
            Console.WriteLine(">>> PLAY MUSIC ON THE PHONE NOW <<<");

            var seen = new List<AudioSessionInfo>();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            while (stopwatch.Elapsed.TotalSeconds < seconds)
            {
                var sessions = suppressor.SnapshotSessions(device);
                foreach (var session in sessions)
                {
                    if (!seen.Any(s => s.SessionId == session.SessionId && s.ProcessId == session.ProcessId))
                    {
                        seen.Add(session);
                        Console.WriteLine($"[{stopwatch.Elapsed:mm\\:ss}] NEW: {session.Describe()}  display='{session.DisplayName}'");
                    }
                }

                await Task.Delay(1000);
            }

            Console.WriteLine($"Total distinct sessions seen: {seen.Count}");
            foreach (var session in seen)
                Console.WriteLine($"  {session.Describe()}  display='{session.DisplayName}'");
            return 0;
        }

        // Diagnostic mode: verify system Bluetooth radio control (Windows.Devices.Radios).
        // Usage: AudioBridge.Probe --radio off|on
        if (args.Length > 0 && args[0].Equals("--radio", StringComparison.OrdinalIgnoreCase))
        {
            var turnOn = args.Length > 1 && args[1].Equals("on", StringComparison.OrdinalIgnoreCase);
            var ok = await ToggleRadioAsync(turnOn);
            Console.WriteLine(ok
                ? $"RESULT: radio successfully set to {(turnOn ? "On" : "Off")}."
                : "RESULT: radio toggle FAILED (see messages above).");
            return ok ? 0 : 6;
        }

        // --- 1. Which paired devices support an audio playback connection (A2DP sink)? ---
        string selector = AudioPlaybackConnection.GetDeviceSelector();
        Console.WriteLine($"A2DP sink device selector: {selector}");

        IReadOnlyList<DeviceInformation> devices;
        try
        {
            devices = await DeviceInformation.FindAllAsync(selector);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FindAllAsync failed: {ex.Message}");
            return 2;
        }

        Console.WriteLine($"Devices that support audio playback connections: {devices.Count}");
        foreach (var d in devices)
            Console.WriteLine($"  - {d.Name,-32} {d.Id}");
        Console.WriteLine();

        if (devices.Count == 0)
        {
            Console.WriteLine("No candidate devices. Turn on the phone's Bluetooth (it must be paired) and re-run.");
            return 3;
        }

        var target = devices.FirstOrDefault(d =>
                       args.Length > 0 && d.Name.Contains(args[0], StringComparison.OrdinalIgnoreCase))
                   ?? devices[0];
        Console.WriteLine($"Target device: {target.Name} ({target.Id})");
        Console.WriteLine();

        var registry = new OutputDeviceRegistry();
        PrintEndpoints(registry, "BEFORE CONNECTION");

        // --- 2. Enable + open the A2DP sink connection ---
        AudioPlaybackConnection? connection = null;
        PhoneAudioSource? source = null;
        try
        {
            connection = AudioPlaybackConnection.TryCreateFromId(target.Id);
            if (connection is null)
            {
                Console.WriteLine("TryCreateFromId returned null - this device cannot host an audio playback connection.");
                return 4;
            }

            connection.StateChanged += (_, _) => Console.WriteLine($"[StateChanged] -> {connection.State}");
            Console.WriteLine($"Initial state      : {connection.State}");

            Console.WriteLine("Calling StartAsync (enables the A2DP sink for this device)...");
            await connection.StartAsync();
            Console.WriteLine($"State after Start  : {connection.State}");

            Console.WriteLine("Calling OpenAsync (connects the phone)...");
            var openTask = connection.OpenAsync().AsTask();
            var finished = await Task.WhenAny(openTask, Task.Delay(TimeSpan.FromSeconds(25)));
            if (finished != openTask)
            {
                Console.WriteLine("OpenAsync timed out after 25 s (is the phone on and in range?).");
            }
            else
            {
                var result = await openTask;
                Console.WriteLine($"OpenAsync result : {result.Status}");
            }

            Console.WriteLine($"State after Open   : {connection.State}");
            Console.WriteLine();

            // --- 3. Diagnostics + patient wait for the A2DP SNK capture endpoint.
            //        The endpoint typically appears once the phone actually streams
            //        audio - so START PLAYING SOMETHING ON THE PHONE.
            void PrintDiagnostics(string title)
            {
                Console.WriteLine($"--- Diagnostics: {title} ---");
                var render = registry.AcquireDevice(null);
                if (render is not null)
                {
                    var suppressor = new AutoPlaybackSuppressor();
                    var sessions = suppressor.SnapshotSessions(render);
                    Console.WriteLine($"  Audio sessions on default render endpoint: {sessions.Count}");
                    foreach (var s in sessions)
                        Console.WriteLine($"    {s.Describe()}  [display: {s.DisplayName}]");
                }

                var allCapture = registry.ScanCaptureEndpointsAllStates()
                    .Where(c => c.Name.Contains("A2DP", StringComparison.OrdinalIgnoreCase)
                             || c.Name.Contains("Redmi", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Console.WriteLine($"  Redmi/A2DP capture endpoints (any state): {allCapture.Count}");
                foreach (var c in allCapture)
                    Console.WriteLine($"    [state {c.State}] {c.Name}   (1=active 2=disabled 4=notpresent)");
                Console.WriteLine();
            }

            PrintDiagnostics("after Open");

            Console.WriteLine(">>> START PLAYING AUDIO ON THE PHONE NOW - waiting up to 45 s for the sink endpoint <<<");
            List<(string Id, string Name)> candidates = new();
            for (var attempt = 1; attempt <= 45 && candidates.Count == 0; attempt++)
            {
                await Task.Delay(1000);
                candidates = registry.ScanCaptureEndpoints()
                    .Where(c => c.Name.Contains("A2DP", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (candidates.Count > 0)
                    Console.WriteLine($"A2DP capture endpoint appeared after {attempt} s.");
            }

            PrintEndpoints(registry, "AFTER OPEN");

            // --- 4. Can we capture the phone's PCM? ---
            Console.WriteLine($"A2DP capture endpoints: {candidates.Count}");
            foreach (var c in candidates)
                Console.WriteLine($"  - {c.Name}");

            if (candidates.Count > 0)
            {
                var captureDevice = registry.AcquireCaptureDevice(candidates[0].Id);
                if (captureDevice is not null)
                {
                    source = new PhoneAudioSource();
                    source.StatusMessage += message => Console.WriteLine($"[capture] {message}");
                    source.CaptureStopped += () => Console.WriteLine("[capture] stream stopped");
                    source.Attach(captureDevice, 48000, 2);

                    Console.WriteLine("Measuring the captured stream for 15 s (keep the music playing)...");
                    var scratch = new float[48000 * 2];
                    var peak = 0.0;
                    var nonZero = 0L;
                    var total = 0L;
                    var deadline = DateTime.UtcNow.AddSeconds(15);
                    while (DateTime.UtcNow < deadline)
                    {
                        var got = source.ReadFrames(scratch);
                        for (var i = 0; i < got * 2; i++)
                        {
                            total++;
                            if (scratch[i] != 0) nonZero++;
                            var a = Math.Abs(scratch[i]);
                            if (a > peak) peak = a;
                        }

                        if (got == 0) await Task.Delay(20);
                    }

                    Console.WriteLine($"  peak {peak:F4}, non-zero samples {nonZero}/{total}");
                    Console.WriteLine(peak > 0.001
                        ? "RESULT: live audio data received from the phone."
                        : "RESULT: endpoint streamed data but all samples were silence.");
                }
            }
            else
            {
                PrintDiagnostics("after 45 s wait");
                Console.WriteLine("No active A2DP SNK capture endpoint appeared.");
            }

            Console.WriteLine();
            Console.WriteLine("Releasing connection (Dispose deactivates the A2DP sink transport)...");
            connection.Dispose();
            connection = null;
            await Task.Delay(1000);
            PrintEndpoints(registry, "AFTER DISPOSE");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ERROR: {ex}");
            return 5;
        }
        finally
        {
            source?.Dispose();
            connection?.Dispose();
            registry.Dispose();
        }

        Console.WriteLine();
        Console.WriteLine("Probe finished.");
        return 0;
    }

    private static async Task<bool> ToggleRadioAsync(bool turnOn)
    {
        try
        {
            var radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
            var radio = radios.FirstOrDefault(r => r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth);
            if (radio is null)
            {
                Console.WriteLine("No Bluetooth radio found.");
                return false;
            }

            Console.WriteLine($"Bluetooth radio state: {radio.State}");

            var access = await Windows.Devices.Radios.Radio.RequestAccessAsync();
            Console.WriteLine($"RequestAccessAsync: {access}");
            if (access != Windows.Devices.Radios.RadioAccessStatus.Allowed) return false;

            var status = await radio.SetStateAsync(
                turnOn ? Windows.Devices.Radios.RadioState.On : Windows.Devices.Radios.RadioState.Off);
            Console.WriteLine($"SetStateAsync result: {status}");
            if (status != Windows.Devices.Radios.RadioAccessStatus.Allowed) return false;

            await Task.Delay(1500); // let the radio stack settle
            Console.WriteLine($"State now: {radio.State}");
            return radio.State == (turnOn
                ? Windows.Devices.Radios.RadioState.On
                : Windows.Devices.Radios.RadioState.Off);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Radio toggle exception: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void PrintEndpoints(OutputDeviceRegistry registry, string title)
    {
        Console.WriteLine($"--- Render endpoints {title} ---");
        foreach (var d in registry.Snapshot())
            Console.WriteLine($"  [RENDER ] {d.DisplayName}{(d.IsDefault ? " (default)" : "")}");

        Console.WriteLine($"--- Capture endpoints {title} ---");
        foreach (var c in registry.ScanCaptureEndpoints())
            Console.WriteLine($"  [CAPTURE] {c.Name}");

        Console.WriteLine();
    }
}