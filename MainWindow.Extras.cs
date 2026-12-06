using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NekNotch;

/// <summary>
/// Live system info (CPU / RAM / GPU / battery), low battery alert, and the update button.
/// Lives in its own file so MainWindow.xaml.cs only needs a few small hook-ins (see PATCH.md).
/// </summary>
public partial class MainWindow
{
    readonly SystemStats _stats = new();
    readonly UpdateChecker _updater = new();
    DispatcherTimer? _statsTimer, _alertTimer, _updateTimer;
    FeaturesWindow? _featuresWindow;
    bool _alertActive, _batteryWarned, _batteryCritical, _updateAnnounced, _installing;
    Brush _chromeBrush = Brushes.White, _dimBrush = Brushes.Gray;

    static readonly Color Red = Color.FromRgb(0xFF, 0x5A, 0x5A);
    static readonly Color Amber = Color.FromRgb(0xFF, 0xB8, 0x4D);
    static readonly Color Green = Color.FromRgb(0x1E, 0xD7, 0x60);

    bool AnyStat => _settings.ShowCpu || _settings.ShowRam || _settings.ShowGpu || _settings.ShowBattery;

    /// <summary>The CPU/RAM/GPU row inside the expanded notch is only shown when nothing is playing.</summary>
    bool StatsInExpanded => AnyStat && !_playing;

    /// <summary>Width of the idle notch: wide enough for the enabled stats when nothing is playing.</summary>
    double IdleWidth
    {
        get
        {
            if (!AnyStat) return 190;
            int n = (_settings.ShowCpu ? 1 : 0) + (_settings.ShowRam ? 1 : 0) + (_settings.ShowGpu ? 1 : 0) + (_settings.ShowBattery ? 1 : 0);
            return Math.Max(190, 70 + 84 * n);
        }
    }

    internal UpdateInfo? PendingUpdate => _updater.Available;
    internal string UpdateStatus => _updater.Status;

    // ---- Setup ------------------------------------------------------------

    void InitExtras()
    {
        StatsText.Visibility = StatsInExpanded ? Visibility.Visible : Visibility.Collapsed;

        _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statsTimer.Tick += (_, _) => StatsTick();
        _statsTimer.Start();

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        _updateTimer.Tick += async (_, _) => { if (_settings.AutoCheckUpdates) await CheckUpdateAsync(false); };
        _updateTimer.Start();

        _ = StartupUpdateCheck();

        _notifications.Enabled = () => _settings.MessageAlerts;
        _notifications.AllApps = () => _settings.AllNotifications;
        _notifications.MessageReceived += OnMessageReceived;
        _notifications.AccessDenied += () =>
            TriggerAlert("Allow notification access in Windows Settings", "\uE783", Amber, 6000);
        _notifications.Start();
    }

    // ---- Message notifications --------------------------------------------

    readonly NotificationWatcher _notifications = new();

    void OnMessageReceived(IncomingMessage m)
    {
        TriggerAlert(m.Sender, "\uE8BD", Color.FromRgb(0x4F, 0xA8, 0xFF), 5000);
        if (m.Body.Length > 0)
        {
            AlertText.Inlines.Add(new Run("   " + m.Body) { FontWeight = FontWeights.Normal, Foreground = _dimBrush });
        }
    }

    /// <summary>Bell button: shows the newest notification Windows is holding right now.</summary>
    async void Notify_Click(object sender, RoutedEventArgs e)
    {
        var m = await _notifications.GetLatestAsync();
        if (m != null) OnMessageReceived(m);
        else TriggerAlert("No notifications", "\uE7E7", Amber, 2500);
    }

    internal void TestMessage() => OnMessageReceived(new IncomingMessage("Juan Dela Cruz", "Hey, are you online?", "Messenger"));

    async Task StartupUpdateCheck()
    {
        await Task.Delay(5000);
        if (_settings.AutoCheckUpdates) await CheckUpdateAsync(false);
    }

    /// <summary>Called from ApplyColors with the colour that suits the current notch background.</summary>
    void ApplyExtrasColors(Color chrome)
    {
        _chromeBrush = new SolidColorBrush(chrome);
        _dimBrush = new SolidColorBrush(Color.FromArgb(0x99, chrome.R, chrome.G, chrome.B));
        StatsText.Foreground = _dimBrush;
        StatsOnly.Foreground = _dimBrush;
        AlertText.Foreground = _chromeBrush;
        LyricAnimator.SetColors(_settings);
        if (AnyStat) { FillStats(StatsText); FillStats(StatsOnly); }
    }

    /// <summary>Fades the extra elements in/out to match the notch state.</summary>
    void ApplyExtrasMode(Mode m)
    {
        StatsText.Visibility = StatsInExpanded ? Visibility.Visible : Visibility.Collapsed;
        Anim(StatsText, OpacityProperty, m == Mode.Expanded && StatsInExpanded ? 1 : 0, 250);
        Anim(StatsOnly, OpacityProperty, (m == Mode.Stats || (m == Mode.Idle && AnyStat)) ? 1 : 0, 200);
        Anim(AlertHost, OpacityProperty, m == Mode.Alert ? 1 : 0, 200);
        // Deferred, because StatsTick can raise a battery alert, which calls ApplyMode again.
        if (m is Mode.Expanded or Mode.Stats or Mode.Idle) Dispatcher.BeginInvoke(new Action(StatsTick));
    }

    // ---- Live stats -------------------------------------------------------

    void StatsTick()
    {
        bool showing = AnyStat && (_mode is Mode.Stats or Mode.Idle || (_mode == Mode.Expanded && StatsInExpanded));
        if (!showing && !_settings.LowBatteryAlert) return;

        _stats.Update();

        if (showing && _settings.ShowGpu) _stats.PollGpu();
        else if (!_settings.ShowGpu) _stats.ReleaseGpu();

        if (showing)
        {
            FillStats(StatsText);
            FillStats(StatsOnly);
        }

        CheckBattery();
    }

    void FillStats(System.Windows.Controls.TextBlock tb)
    {
        tb.Inlines.Clear();

        void Add(string label, string value, Color? tint)
        {
            if (tb.Inlines.Count > 0) tb.Inlines.Add(new Run("     "));
            tb.Inlines.Add(new Run(label + " ") { Foreground = _dimBrush });
            tb.Inlines.Add(new Run(value)
            {
                FontWeight = FontWeights.SemiBold,
                Foreground = tint is Color c ? new SolidColorBrush(c) : _chromeBrush
            });
        }

        static Color? HighIsBad(int v) => v >= 90 ? Red : v >= 75 ? Amber : null;

        if (_settings.ShowCpu) Add("CPU", _stats.Cpu < 0 ? "—" : $"{_stats.Cpu}%", HighIsBad(_stats.Cpu));
        if (_settings.ShowRam) Add("RAM", _stats.Ram < 0 ? "—" : $"{_stats.Ram}%", HighIsBad(_stats.Ram));
        if (_settings.ShowGpu) Add("GPU", _stats.Gpu < 0 ? "—" : $"{_stats.Gpu}%", HighIsBad(_stats.Gpu));
        if (_settings.ShowBattery)
        {
            if (_stats.Battery < 0) Add("BAT", "No battery", null);
            else
            {
                Color? tint = _stats.Charging ? Green
                    : _stats.Battery <= _settings.LowBatteryThreshold ? Red
                    : _stats.Battery <= 40 ? Amber : null;
                Add("BAT", $"{_stats.Battery}%" + (_stats.Charging ? " ⚡" : ""), tint);
            }
        }
    }

    // ---- Low battery alert ------------------------------------------------

    void CheckBattery()
    {
        if (!_settings.LowBatteryAlert || _stats.Battery < 0) return;

        int level = _stats.Battery, threshold = _settings.LowBatteryThreshold;

        // Re-arm once plugged in or comfortably above the threshold again.
        if (_stats.Charging || level > threshold + 3)
        {
            _batteryWarned = _batteryCritical = false;
            return;
        }

        if (level <= 10 && threshold > 10 && !_batteryCritical)
        {
            _batteryCritical = _batteryWarned = true;
            TriggerAlert($"Battery critical  {level}%", "\uE850", Red, 8000);
        }
        else if (level <= threshold && !_batteryWarned)
        {
            _batteryWarned = true;
            TriggerAlert($"Low battery  {level}%", "\uE850", Amber, 7000);
        }
    }

    /// <summary>Pops the notch open with a message. <paramref name="ms"/> of 0 keeps it up until EndAlert.</summary>
    internal void TriggerAlert(string text, string icon, Color color, int ms)
    {
        AlertText.Text = text;
        AlertIcon.Text = icon;
        AlertIcon.Foreground = new SolidColorBrush(color);
        AlertIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(500))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });

        _alertActive = true;
        _alertTimer?.Stop();
        if (ms > 0)
        {
            _alertTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            _alertTimer.Tick += (_, _) => { _alertTimer!.Stop(); EndAlert(); };
            _alertTimer.Start();
        }
        ApplyMode(force: true);
    }

    void EndAlert()
    {
        _alertActive = false;
        AlertIcon.BeginAnimation(OpacityProperty, null);
        AlertIcon.Opacity = 1;
        ApplyMode(force: true);
    }

    internal void TestAlert() => TriggerAlert("Low battery  15%", "\uE850", Amber, 4000);

    // ---- Updates ----------------------------------------------------------

    internal async Task CheckUpdateAsync(bool manual)
    {
        var info = await _updater.CheckAsync();
        ApplyUpdateUi();
        if (info != null && (manual || !_updateAnnounced))
        {
            _updateAnnounced = true;
            TriggerAlert($"Update v{UpdateChecker.Fmt(info.Version)} available", "\uE896", Green, 5000);
        }
    }

    void ApplyUpdateUi()
    {
        var info = _updater.Available;
        var vis = info != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateBtn.Visibility = vis;
        UpdateItem.Visibility = vis;
        if (info == null) return;
        string v = UpdateChecker.Fmt(info.Version);
        UpdateBtn.ToolTip = $"Update to v{v}";
        UpdateItem.Header = $"Update to v{v} (install now)";
    }

    async void Update_Click(object sender, RoutedEventArgs e) => await InstallUpdateAsync();

    internal async Task InstallUpdateAsync()
    {
        var info = _updater.Available;
        if (info == null || _installing) return;
        _installing = true;
        try
        {
            if (info.AssetUrl == null)
            {
                // No installer attached to the release: open the release page instead.
                Process.Start(new ProcessStartInfo(info.PageUrl) { UseShellExecute = true });
                return;
            }

            TriggerAlert("Downloading update…", "\uE896", Green, 0);
            var progress = new Progress<double>(p => AlertText.Text = $"Downloading update…  {p:P0}");
            var path = await _updater.DownloadAsync(info, progress);
            if (path == null)
            {
                TriggerAlert("Update download failed", "\uE783", Red, 4000);
                return;
            }

            AlertText.Text = "Starting installer…";
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            await Task.Delay(700);
            Application.Current.Shutdown();
        }
        catch
        {
            TriggerAlert("Update failed", "\uE783", Red, 4000);
        }
        finally
        {
            _installing = false;
        }
    }

    // ---- Info, alerts & colors window -------------------------------------

    void Features_Click(object sender, RoutedEventArgs e)
    {
        if (_featuresWindow != null) { _featuresWindow.Activate(); return; }

        _featuresWindow = new FeaturesWindow(this, _settings);
        _featuresWindow.Closed += (_, _) =>
        {
            _featuresWindow = null;
            _settings.Save();
            if (_settingsWindow != null) return; // the settings window still owns the preview

            _preview = null;
            _peakExpanded = _peakCompact = 0;
            if (!_hasTrack)
            {
                TitleText.Text = ArtistText.Text = "";
                LyricAnimator.SetPlain(MiniLine, "");
                LyricAnimator.SetPlain(CurrLine, "");
            }
            _lastSig = -99;
            ApplyMode(force: true);
        };
        _featuresWindow.Show();
        _featuresWindow.Activate();
        if (_settingsWindow == null) PreviewSize(false);
    }

    /// <summary>Called by the Features window whenever a value changes, so the notch updates live.</summary>
    internal void ExtrasChanged(bool replay = false, bool showExpanded = false)
    {
        StatsText.Visibility = StatsInExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (!AnyStat) { StatsText.Inlines.Clear(); StatsOnly.Inlines.Clear(); }
        _peakExpanded = 0;
        ApplyColors(); // also pushes the animation colours
        if (!showExpanded) ApplyMode(force: true); // resizes the idle notch when stats are switched on/off

        ApplyLights();
        if (showExpanded) PreviewSize(true);
        else if (replay) ReplayLine();
    }
}
