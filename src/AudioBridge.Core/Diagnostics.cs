using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AudioBridge.Core;

/// <summary>
/// Builds a human-readable diagnostic report (status, settings, endpoints, log tail).
/// Everything is local; the report is only shown/copied by the user - never transmitted.
/// </summary>
public static class DiagnosticsReport
{
    public static string Build(
        AppSettings settings,
        string bluetoothStatus,
        string connectionStatus,
        string outputStatus,
        IEnumerable<string> endpoints,
        string? logTail = null,
        string? extra = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("AudioBridge diagnostics");
        sb.AppendLine($"Generated : {DateTimeOffset.Now:O}");
        sb.AppendLine($"Version   : {typeof(DiagnosticsReport).Assembly.GetName().Version?.ToString() ?? "dev"}");
        sb.AppendLine($"OS        : {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($"Runtime   : {Environment.Version}");
        sb.AppendLine();
        sb.AppendLine("== Status ==");
        sb.AppendLine($"Bluetooth  : {bluetoothStatus}");
        sb.AppendLine($"Connection : {connectionStatus}");
        sb.AppendLine($"Output     : {outputStatus}");
        sb.AppendLine();
        sb.AppendLine("== Settings ==");
        sb.AppendLine(JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        sb.AppendLine();
        sb.AppendLine("== Audio endpoints ==");
        foreach (var endpoint in endpoints)
            sb.AppendLine(endpoint);
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(logTail))
        {
            sb.AppendLine("== Log tail ==");
            sb.AppendLine(logTail);
            sb.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(extra))
        {
            sb.AppendLine("== Extra ==");
            sb.AppendLine(extra);
            sb.AppendLine();
        }

        return sb.ToString();
    }
}