namespace AudioBridge.Service;

/// <summary>UI-layer notification sink (implemented by the tray icon / toast layer).</summary>
public interface INotifier
{
    void Notify(string title, string message);
}

/// <summary>Discards notifications; used in tests and when notifications are disabled.</summary>
public sealed class NullNotifier : INotifier
{
    public static readonly NullNotifier Instance = new();
    public void Notify(string title, string message) { }
}

/// <summary>
/// De-duplicates notifications so the user is never spammed: the same key is not
/// repeated within the cooldown window (spec: "notify the user only once for fallback
/// or repeated failure", "not repeatedly interrupt the user").
/// </summary>
public sealed class NotificationDeduper
{
    private readonly Dictionary<string, DateTimeOffset> _last = new();
    private readonly object _sync = new();
    private readonly TimeSpan _cooldown;

    public NotificationDeduper(TimeSpan? cooldown = null) => _cooldown = cooldown ?? TimeSpan.FromMinutes(5);

    public bool ShouldNotify(string key)
    {
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            if (_last.TryGetValue(key, out var last) && now - last < _cooldown) return false;
            _last[key] = now;
            return true;
        }
    }

    public void Reset()
    {
        lock (_sync) _last.Clear();
    }
}