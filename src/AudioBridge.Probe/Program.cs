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

            // --- 3. What changed on the audio endpoints? ---
            await Task.Delay(2000);
            PrintEndpoints(registry, "AFTER OPEN");

            // --- 4. Can we capture the phone's PCM? ---
            var candidates = registry.ScanCaptureEndpoints()
                .Where(c => c.Name.Contains("A2DP", StringComparison.OrdinalIgnoreCase))
                .ToList();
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

                    Console.WriteLine(">>> PLAY AUDIO ON THE PHONE NOW - measuring for 8 seconds <<<");
                    var scratch = new float[48000 * 2];
                    var peak = 0.0;
                    var nonZero = 0L;
                    var total = 0L;
                    var deadline = DateTime.UtcNow.AddSeconds(8);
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
                        : "RESULT: endpoint streamed data but all samples were silence (play something on the phone and re-run).");
                }
            }
            else
            {
                Console.WriteLine();
                Console.WriteLine("No A2DP SNK capture endpoint appeared.");
                Console.WriteLine("Listen on the PC: if phone audio is audible, Windows routed it internally to the default output.");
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