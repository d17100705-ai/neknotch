using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NekNotch;

/// <summary>One incoming message: who sent it, the text, and which app showed it.</summary>
public record IncomingMessage(string Sender, string Body, string App);

/// <summary>
/// Watches Windows toast notifications (Messenger in Chrome/Edge, Discord, Telegram, ...)
/// and reports the sender's name. Polls instead of using the change event, because the
/// event does not work for apps without package identity.
/// </summary>
public sealed class NotificationWatcher
{
    // Notifications from these apps count as messages (matched against the app's display name).
    static readonly string[] AppKeywords =
    {
        "chrome", "edge", "firefox", "brave", "opera", "vivaldi",
        "messenger", "facebook", "instagram", "whatsapp", "telegram", "discord", "slack", "signal", "viber", "line"
    };

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly HashSet<uint> _seen = new();
    UserNotificationListener? _listener;
    bool _primed, _busy;

    public Func<bool> Enabled { get; set; } = () => true;
    /// <summary>True: every app's notification is shown. False: only browsers and chat apps.</summary>
    public Func<bool> AllApps { get; set; } = () => true;
    public event Action<IncomingMessage>? MessageReceived;
    /// <summary>Raised once if Windows refuses notification access.</summary>
    public event Action? AccessDenied;

    public async void Start()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var status = await _listener.RequestAccessAsync();
            if (status != UserNotificationListenerAccessStatus.Allowed)
                AccessDenied?.Invoke(); // keep trying anyway: it may still work
            _timer.Tick += async (_, _) => await PollAsync();
            _timer.Start();
        }
        catch { /* not supported on this system: just skip the feature */ }
    }

    static IncomingMessage? Parse(UserNotification n)
    {
        string app = n.AppInfo?.DisplayInfo?.DisplayName ?? "";
        var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
        var texts = binding?.GetTextElements().Select(t => t.Text).ToList();
        if (texts == null || texts.Count == 0 || string.IsNullOrWhiteSpace(texts[0])) return null;
        return new IncomingMessage(texts[0].Trim(), texts.Count > 1 ? texts[1].Trim() : "", app);
    }

    /// <summary>The newest notification currently in the Windows Action Center (any app), or null.</summary>
    public async Task<IncomingMessage?> GetLatestAsync()
    {
        try
        {
            _listener ??= UserNotificationListener.Current;
            var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            return list.OrderByDescending(n => n.CreationTime).Select(Parse).FirstOrDefault(m => m != null);
        }
        catch { return null; }
    }

    async Task PollAsync()
    {
        if (_busy || _listener == null) return;
        _busy = true;
        try
        {
            var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var current = new HashSet<uint>();
            foreach (var n in list)
            {
                current.Add(n.Id);
                if (!_seen.Add(n.Id) || !_primed || !Enabled()) continue; // old, or first scan

                var msg = Parse(n);
                if (msg == null) continue;
                if (!AllApps() && !AppKeywords.Any(k => msg.App.Contains(k, StringComparison.OrdinalIgnoreCase))) continue;
                MessageReceived?.Invoke(msg);
            }
            _seen.IntersectWith(current); // forget notifications that were dismissed
            _primed = true;
        }
        catch { }
        finally { _busy = false; }
    }
}
