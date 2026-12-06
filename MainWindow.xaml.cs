using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NekNotch;

public partial class MainWindow : Window
{
    // ---- Tweakables -------------------------------------------------------

    /// <summary>Shift lyrics earlier (+) or later (-) in seconds if they feel out of sync.</summary>
    const double LyricOffsetSeconds = 0.25;

    /// <summary>The notch never grows taller than this (before the size scale) when fitting long lyrics.</summary>
    const double MaxNotchHeight = 420;

    // -----------------------------------------------------------------------

    enum Mode { Idle, Compact, Expanded, Hidden, Peek, Stats, Alert }

    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    GlobalSystemMediaTransportControlsSession? _session;
    DispatcherTimer _timer = null!;
    DispatcherTimer _leaveTimer = null!;
    CancellationTokenSource? _cts;
    Mode _mode = (Mode)(-1);
    bool _hover, _playing, _hasTrack, _lyricsLoaded;
    string _title = "", _artist = "", _trackKey = "";
    List<LyricLine>? _lines;
    int _lastSig = -99;
    double _lineStart, _lineLength = 1, _karaoke = -1, _lastPos;
    readonly AppSettings _settings = AppSettings.Load();
    SettingsWindow? _settingsWindow;
    Mode? _preview; // forces a state while the settings window is open

    // Auto-fit: the tallest size the lyrics have needed for the current song.
    // Only grows (until the track changes) so the notch doesn't bob between short and long lines.
    double _peakExpanded, _peakCompact, _targetH;

    // Volume
    bool _volDrag, _muted;
    double _vol = 0.5;
    int _tickCount;

    // Progress bar
    bool _progDrag;
    double _pos, _dur;

    public MainWindow()
    {
        InitializeComponent();
    }

    // ---- Window setup -----------------------------------------------------

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    void Window_SourceInitialized(object? sender, EventArgs e)
    {
        // Don't steal focus, don't show in Alt-Tab.
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Top = 0;
        FitWindow();
        BuildAnimationMenu();
        BuildHiddenAppsMenu();
        StartupItem.IsChecked = IsStartupEnabled();

        _leaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _leaveTimer.Tick += (_, _) => { _leaveTimer.Stop(); if (_volDrag) return; _hover = false; ApplyMode(); };

        ApplyColors();
        InitExtras();
        InitLights();
        ApplyMode(force: true);

        try
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.SessionsChanged += (_, _) => Dispatcher.InvokeAsync(PickSession);
            PickSession();
        }
        catch { /* media controls unavailable */ }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    // ---- Hide in specific apps --------------------------------------------
    // "Hide in this app" remembers the app that is in front (e.g. chrome). While that app is the
    // active window the notch is hidden; switch to any other window and it shows again.

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    bool _appHidden;
    uint _fgPid;
    string? _fgName;
    Brush _notchBrush = Brushes.Black;
    string? _lastApp; // the last app in front that wasn't Nek Notch itself

    void UpdateForegroundApp()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId) return; // our own windows: keep the current state

        if (pid != _fgPid)
        {
            _fgPid = pid;
            try { using var proc = Process.GetProcessById((int)pid); _fgName = proc.ProcessName; }
            catch { _fgName = null; }
        }
        if (_fgName == null) return;

        if (_lastApp != _fgName)
        {
            _lastApp = _fgName;
            // Show which app will be hidden, so it is clear the app was detected.
            HideAppBtn.ToolTip = $"Hide in {_lastApp} (it comes back in other windows)";
            HideAppItem.Header = $"Hide in {_lastApp}";
        }

        bool hide = _settings.HiddenApps.Contains(_fgName, StringComparer.OrdinalIgnoreCase);
        if (hide == _appHidden) return;
        _appHidden = hide;
        if (hide)
        {
            _leaveTimer.Stop();
            _hover = false;
            Hide();
        }
        else
        {
            Show();
            ApplyMode(force: true);
        }
    }

    void HideInApp_Click(object sender, RoutedEventArgs e)
    {
        var app = _lastApp;
        if (string.IsNullOrEmpty(app))
        {
            HideAppItem.Header = "Hide in the app in front (switch to another app first)";
            return;
        }
        if (!_settings.HiddenApps.Contains(app, StringComparer.OrdinalIgnoreCase))
        {
            _settings.HiddenApps.Add(app);
            _settings.Save();
        }
        BuildHiddenAppsMenu();
        UpdateForegroundApp(); // hides right away, since that app is still in front
    }

    void BuildHiddenAppsMenu()
    {
        HiddenAppsMenu.Items.Clear();
        if (_settings.HiddenApps.Count == 0)
        {
            HiddenAppsMenu.Items.Add(new System.Windows.Controls.MenuItem { Header = "(none)", IsEnabled = false });
            return;
        }
        foreach (var app in _settings.HiddenApps.ToList())
        {
            var item = new System.Windows.Controls.MenuItem { Header = $"Show again in {app}" };
            item.Click += (_, _) =>
            {
                _settings.HiddenApps.RemoveAll(x => x.Equals(app, StringComparison.OrdinalIgnoreCase));
                _settings.Save();
                BuildHiddenAppsMenu();
                UpdateForegroundApp();
            };
            HiddenAppsMenu.Items.Add(item);
        }
    }

    // ---- Spotify session --------------------------------------------------

    void PickSession()
    {
        var s = _mgr?.GetSessions().FirstOrDefault(x =>
            x.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase));
        HookSession(s);
    }

    void HookSession(GlobalSystemMediaTransportControlsSession? s)
    {
        if (_session != null) _session.MediaPropertiesChanged -= OnPropsChanged;
        _session = s;
        if (s != null) s.MediaPropertiesChanged += OnPropsChanged;
        _ = LoadTrackAsync();
    }

    void OnPropsChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs a)
        => Dispatcher.InvokeAsync(async () => await LoadTrackAsync());

    async Task LoadTrackAsync()
    {
        var s = _session;
        if (s == null)
        {
            _hasTrack = false; _playing = false; _title = _artist = _trackKey = "";
            _lines = null; _lyricsLoaded = false; _lastSig = -99;
            TitleText.Text = ArtistText.Text = MiniLine.Text = "";
            ApplyMode();
            return;
        }

        GlobalSystemMediaTransportControlsSessionMediaProperties p;
        try { p = await s.TryGetMediaPropertiesAsync(); }
        catch { return; }
        if (s != _session) return;

        _title = p.Title ?? "";
        _artist = p.Artist ?? "";
        _hasTrack = _title.Length > 0;
        TitleText.Text = _title;
        ArtistText.Text = _artist;
        _ = LoadArtAsync(p.Thumbnail);

        var key = $"{_artist}|{_title}";
        if (key != _trackKey)
        {
            _trackKey = key;
            _lines = null;
            _lyricsLoaded = false;
            _lastSig = -99;
            _peakExpanded = _peakCompact = 0;
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;

            // Spotify ads have no artist, so skip the lookup for them.
            if (_hasTrack && _artist.Length > 0)
            {
                var tl = s.GetTimelineProperties();
                var dur = (tl.EndTime - tl.StartTime).TotalSeconds;
                var lines = await LyricsService.GetAsync(_title, _artist, p.AlbumTitle ?? "", dur, ct);
                if (ct.IsCancellationRequested) return;
                _lines = lines;
            }
            _lyricsLoaded = true;
            _lastSig = -99;
        }
        ApplyMode();
    }

    async Task LoadArtAsync(IRandomAccessStreamReference? thumb)
    {
        try
        {
            if (thumb == null) { ArtBrush.ImageSource = null; return; }
            using var ras = await thumb.OpenReadAsync();
            using var stream = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            ArtBrush.ImageSource = bmp;
        }
        catch { ArtBrush.ImageSource = null; }
    }

    // ---- Per-tick sync ----------------------------------------------------

    void Tick()
    {
        UpdateForegroundApp();

        bool playing = false;
        double pos = 0, dur = 0;
        var s = _session;
        if (s != null)
        {
            try
            {
                playing = s.GetPlaybackInfo().PlaybackStatus ==
                          GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var tl = s.GetTimelineProperties();
                pos = tl.Position.TotalSeconds;
                if (playing) pos += (DateTimeOffset.Now - tl.LastUpdatedTime).TotalSeconds;
                if (pos < 0) pos = 0;
                dur = (tl.EndTime - tl.StartTime).TotalSeconds;
                if (dur > 0 && pos > dur) pos = dur;
            }
            catch { }
        }

        if (playing != _playing)
        {
            _playing = playing;
            PlayBtn.Content = playing ? "\uE769" : "\uE768";
            // The stats row appears/disappears with playback, so re-layout when expanded.
            if (_mode == Mode.Expanded) { _peakExpanded = 0; ApplyMode(force: true); }
            else ApplyMode();
        }

        _pos = pos;
        _dur = dur;
        if (_mode == Mode.Expanded && !_progDrag) SetProgressUi(pos, dur);

        UpdateLyrics(pos + LyricOffsetSeconds);
        _lastPos = pos + LyricOffsetSeconds;
        UpdateKaraoke(_lastPos);

        // Pick up volume changes made elsewhere (keyboard keys, mixer) twice a second.
        if (_mode == Mode.Expanded && !_volDrag && ++_tickCount % 5 == 0) RefreshVolume();
    }

    void UpdateLyrics(double pos)
    {
        int idx = -1;
        if (_lines != null)
        {
            int lo = 0, hi = _lines.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_lines[mid].Time <= pos) { idx = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
        }

        int sig = _lines == null ? (_lyricsLoaded ? -3 : -4) : idx;
        if (sig == _lastSig) return;
        _lastSig = sig;

        if (_lines == null)
        {
            LyricAnimator.SetPlain(MiniLine, _title.Length > 0 ? (_artist.Length > 0 ? $"{_title} — {_artist}" : _title) : "");
            PrevLine.Text = "";
            LyricAnimator.SetPlain(CurrLine, _hasTrack ? (_lyricsLoaded ? "No synced lyrics found" : "Loading lyrics…") : "");
            NextLine.Text = "";
            RefreshSize();
            return;
        }

        string L(int i) => i < 0 || i >= _lines.Count ? ""
            : string.IsNullOrWhiteSpace(_lines[i].Text) ? "♪" : _lines[i].Text;

        var cur = idx < 0 ? "♪" : L(idx);
        PrevLine.Text = L(idx - 1);
        NextLine.Text = L(idx + 1);
        ShowLine(cur);
        RefreshSize();

        // Remember this line's timing for the karaoke fill.
        _lineStart = idx < 0 ? 0 : _lines[idx].Time;
        double gap = idx + 1 < _lines.Count ? _lines[idx + 1].Time - _lineStart : 5;
        _lineLength = Math.Max(0.3, Math.Min(gap * 0.95, Math.Max(1.5, cur.Length * 0.12)));
        _karaoke = -1;
    }

    // ---- Lyric animation --------------------------------------------------

    void ShowLine(string text)
    {
        LyricAnimator.Show(MiniLine, text, _settings.Animation);
        LyricAnimator.Show(CurrLine, text, _settings.Animation);
    }

    void UpdateKaraoke(double pos)
    {
        if (_settings.Animation != LyricAnimation.Karaoke || _lines == null) return;
        double p = Math.Clamp((pos - _lineStart) / _lineLength, 0, 1);
        if (Math.Abs(p - _karaoke) < 0.001) return; // paused or finished
        _karaoke = p;
        LyricAnimator.SetKaraokeProgress(MiniLine, p, 100);
        LyricAnimator.SetKaraokeProgress(CurrLine, p, 100);
    }

    void BuildAnimationMenu()
    {
        foreach (var a in Enum.GetValues<LyricAnimation>())
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = LyricAnimator.Label(a), Tag = a, IsChecked = a == _settings.Animation
            };
            item.Click += (_, _) => SetAnimation(a);
            AnimationMenu.Items.Add(item);
        }
    }

    void SetAnimation(LyricAnimation a)
    {
        _settings.Animation = a;
        _settings.Save();
        CheckAnimationMenu();
        _settingsWindow?.SyncAnimation();
        ReplayLine();
    }

    void CheckAnimationMenu()
    {
        foreach (System.Windows.Controls.MenuItem item in AnimationMenu.Items)
            item.IsChecked = (LyricAnimation)item.Tag == _settings.Animation;
    }

    /// <summary>Plays the selected animation again on the line that is showing.</summary>
    void ReplayLine()
    {
        var text = CurrLine.Text;
        if (text.Length == 0) return;
        ShowLine(text);
        _karaoke = -1;
        if (_settings.Animation == LyricAnimation.Karaoke && (!_playing || _lines == null))
        {
            // Nothing is playing to drive the fill, so demonstrate it over two seconds.
            _karaoke = Math.Clamp((_lastPos - _lineStart) / _lineLength, 0, 1);
            LyricAnimator.SetKaraokeProgress(MiniLine, 1, 2000);
            LyricAnimator.SetKaraokeProgress(CurrLine, 1, 2000);
        }
    }

    // ---- Colours ------------------------------------------------------------

    static Color ParseColor(string? s, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(s ?? ""); }
        catch { return fallback; }
    }

    /// <summary>Applies the notch and lyric colours from the settings.</summary>
    void ApplyColors()
    {
        var notch = ParseColor(_settings.NotchColor, Colors.Black);
        var lyric = ParseColor(_settings.LyricColor, Colors.White);

        _notchBrush = new SolidColorBrush(notch);
        if (_mode != Mode.Hidden) Notch.Background = _notchBrush;

        var lyricBrush = new SolidColorBrush(lyric);
        LyricAnimator.LyricBrush = lyricBrush;
        var dim = new SolidColorBrush(Color.FromArgb(0x66, lyric.R, lyric.G, lyric.B));
        PrevLine.Foreground = dim;
        NextLine.Foreground = dim;
        foreach (var tb in new[] { MiniLine, CurrLine })
            if (tb.Foreground is SolidColorBrush) tb.Foreground = lyricBrush;

        // Title, buttons and volume bar switch to dark when the notch is a light colour.
        double lum = (0.299 * notch.R + 0.587 * notch.G + 0.114 * notch.B) / 255;
        var chrome = new SolidColorBrush(lum > 0.6 ? Colors.Black : Colors.White);
        TitleText.Foreground = chrome;
        PeekText.Foreground = chrome;
        VolFill.Background = chrome;
        ProgFill.Background = chrome;
        VolThumb.Fill = chrome;
        Resources["IconFg"] = chrome;
        ApplyExtrasColors(chrome.Color);
    }

    // ---- Notch states & animation ----------------------------------------

    void ApplyMode(bool force = false, int ms = 350)
    {
        Mode m = _preview ??
            (_alertActive ? Mode.Alert
            : _settings.Hidden ? (_hover ? Mode.Peek : Mode.Hidden)
            : (_hover && _hasTrack) ? Mode.Expanded
            : (_hover && AnyStat) ? Mode.Stats
            : (_hasTrack && _playing) ? Mode.Compact
            : Mode.Idle);
        if (m == _mode && !force) return;
        _mode = m;

        var (w, h) = TargetSize(m);
        _targetH = h;

        // Keep the compact row vertically centered when the notch is made taller.
        Header.Height = m == Mode.Compact ? Math.Max(38, h - 16) : 38;

        // Alpha 1 is invisible to the eye but still receives the mouse (alpha 0 would not).
        Notch.Background = m == Mode.Hidden
            ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
            : _notchBrush;
        Notch.Cursor = m == Mode.Peek ? Cursors.Hand : null;
        HideItem.Header = _settings.Hidden ? "Show notch" : "Hide notch";

        bool open = m is Mode.Compact or Mode.Expanded;
        Anim(Notch, WidthProperty, w, ms);
        Anim(Notch, HeightProperty, h, ms);
        Anim(Content, OpacityProperty, open ? 1 : 0, 200);
        Anim(PeekText, OpacityProperty, m == Mode.Peek ? 1 : 0, 150);
        Anim(MiniHost, OpacityProperty, m == Mode.Compact ? 1 : 0, 150);
        Anim(TitleStack, OpacityProperty, m == Mode.Expanded ? 1 : 0, 200);
        Anim(Controls, OpacityProperty, m == Mode.Expanded ? 1 : 0, 200);
        Anim(Lyrics, OpacityProperty, m == Mode.Expanded ? 1 : 0, 250);
        Anim(VolumeRow, OpacityProperty, m == Mode.Expanded ? 1 : 0, 250);
        Anim(ProgressRow, OpacityProperty, m == Mode.Expanded ? 1 : 0, 250);
        ApplyExtrasMode(m);
        Controls.IsHitTestVisible = m == Mode.Expanded;
        VolumeRow.IsHitTestVisible = m == Mode.Expanded;
        ProgressRow.IsHitTestVisible = m == Mode.Expanded;

        if (m == Mode.Expanded) { RefreshVolume(); SetProgressUi(_pos, _dur); }
    }

    // ---- Auto-fit: grow the notch when the lyrics need more room ---------

    /// <summary>Width and height the notch should have in a given mode, including room for long lyrics.</summary>
    (double w, double h) TargetSize(Mode m)
    {
        switch (m)
        {
            case Mode.Expanded:
            {
                double w = _settings.ExpandedWidth;
                double inner = w - Content.Margin.Left - Content.Margin.Right;
                double lyricsH = MeasureText(PrevLine, inner)
                               + MeasureText(CurrLine, inner) + CurrLine.Margin.Top + CurrLine.Margin.Bottom
                               + MeasureText(NextLine, inner);
                double needed = Content.Margin.Top + Content.Margin.Bottom
                              + 38 /* header */
                              + Lyrics.Margin.Top + Lyrics.Margin.Bottom + lyricsH
                              + ProgressRow.Height + VolumeRow.Height + (StatsInExpanded ? StatsText.Height : 0)
                              + 2;
                _peakExpanded = Math.Max(_peakExpanded, needed);
                return (w, Math.Min(MaxNotchHeight, Math.Max(_settings.ExpandedHeight, _peakExpanded)));
            }
            case Mode.Compact:
            {
                double w = _settings.CompactWidth;
                // The compact line sits between the album art and the right edge (46px reserved on each side).
                double inner = w - Content.Margin.Left - Content.Margin.Right - MiniHost.Margin.Left - MiniHost.Margin.Right;
                double needed = Content.Margin.Top + Content.Margin.Bottom + Math.Max(38, MeasureText(MiniLine, inner));
                _peakCompact = Math.Max(_peakCompact, needed);
                return (w, Math.Min(MaxNotchHeight, Math.Max(_settings.CompactHeight, _peakCompact)));
            }
            case Mode.Stats:
                return (340, 46);
            case Mode.Alert:
                return (340, 48);
            case Mode.Hidden:
                return (190, 6);
            default:
                return (IdleWidth, 30);
        }
    }

    /// <summary>Re-checks the needed height after the lyric text changed and animates the notch if it must grow.</summary>
    void RefreshSize()
    {
        if (_mode is not (Mode.Compact or Mode.Expanded)) return;
        var (_, h) = TargetSize(_mode);
        if (Math.Abs(h - _targetH) < 0.5) return;
        _targetH = h;
        Header.Height = _mode == Mode.Compact ? Math.Max(38, h - 16) : 38;
        Anim(Notch, HeightProperty, h, 300);
    }

    /// <summary>Height of <paramref name="text"/> when wrapped to <paramref name="width"/>, using the TextBlock's font.</summary>
    double MeasureText(System.Windows.Controls.TextBlock tb, double width)
    {
        // An empty line still takes one line of height (e.g. no previous line at the start of a song).
        string text = string.IsNullOrEmpty(tb.Text) ? "A" : tb.Text;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch),
            tb.FontSize, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(20, width),
            TextAlignment = TextAlignment.Center,
        };
        return ft.Height;
    }

    static void Anim(UIElement el, DependencyProperty dp, double to, int ms)
    {
        el.BeginAnimation(dp, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    // ---- Input ------------------------------------------------------------

    void Notch_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _leaveTimer.Stop();
        _hover = true;
        ApplyMode();
    }

    void Notch_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _leaveTimer.Stop();
        _leaveTimer.Start();
    }

    // ---- Progress bar -----------------------------------------------------

    static string Fmt(double sec)
    {
        if (sec < 0 || double.IsNaN(sec)) sec = 0;
        var t = TimeSpan.FromSeconds(sec);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    void SetProgressUi(double pos, double dur)
    {
        double w = ProgTrack.ActualWidth;
        double frac = dur > 0 ? Math.Clamp(pos / dur, 0, 1) : 0;
        if (w > 0) ProgFill.Width = w * frac;
        PosText.Text = Fmt(pos);
        DurText.Text = dur > 0 ? Fmt(dur) : "--:--";
    }

    void ProgTrack_SizeChanged(object sender, SizeChangedEventArgs e) => SetProgressUi(_pos, _dur);

    double ProgFractionFromMouse(System.Windows.Input.MouseEventArgs e)
    {
        double w = ProgTrack.ActualWidth;
        return w <= 0 ? 0 : Math.Clamp(e.GetPosition(ProgTrack).X / w, 0, 1);
    }

    void Prog_Down(object sender, MouseButtonEventArgs e)
    {
        if (_dur <= 0) return;
        _progDrag = true;
        ProgTrack.CaptureMouse();
        SetProgressUi(ProgFractionFromMouse(e) * _dur, _dur);
        e.Handled = true;
    }

    void Prog_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_progDrag) SetProgressUi(ProgFractionFromMouse(e) * _dur, _dur);
    }

    async void Prog_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_progDrag) return;
        _progDrag = false;
        ProgTrack.ReleaseMouseCapture();
        e.Handled = true;
        double target = ProgFractionFromMouse(e) * _dur;
        _pos = target;
        SetProgressUi(target, _dur);
        try { if (_session != null) await _session.TryChangePlaybackPositionAsync((long)(target * 10_000_000)); }
        catch { }
        if (!Notch.IsMouseOver) { _leaveTimer.Stop(); _leaveTimer.Start(); }
    }

    // ---- Volume -----------------------------------------------------------

    void RefreshVolume()
    {
        var (v, muted) = SpotifyVolume.Read();
        if (v < 0) { VolText.Text = "—"; return; } // Spotify has no audio session yet (nothing played)
        SetVolumeUi(v, muted);
    }

    void SetVolumeUi(double v, bool muted)
    {
        _vol = v;
        _muted = muted;
        double w = VolTrack.ActualWidth;
        if (w > 11)
        {
            double x = v * (w - 11);
            VolThumb.Margin = new Thickness(x, 0, 0, 0);
            VolFill.Width = x + 5.5;
        }
        VolFill.Opacity = muted ? 0.4 : 1;
        VolText.Text = muted ? "Mute" : $"{Math.Round(v * 100)}%";
        VolIcon.Content = muted || v <= 0 ? "\uE74F"      // mute
                        : v < 0.34 ? "\uE993"
                        : v < 0.67 ? "\uE994"
                        : "\uE995";
    }

    void VolTrack_SizeChanged(object sender, SizeChangedEventArgs e) => SetVolumeUi(_vol, _muted);

    void SetVolumeFromMouse(System.Windows.Input.MouseEventArgs e)
    {
        double w = VolTrack.ActualWidth;
        if (w <= 11) return;
        double v = Math.Clamp((e.GetPosition(VolTrack).X - 5.5) / (w - 11), 0, 1);
        SpotifyVolume.Set(v);
        SetVolumeUi(v, false);
    }

    void Vol_Down(object sender, MouseButtonEventArgs e)
    {
        _volDrag = true;
        VolTrack.CaptureMouse();
        SetVolumeFromMouse(e);
        e.Handled = true;
    }

    void Vol_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_volDrag) SetVolumeFromMouse(e);
    }

    void Vol_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_volDrag) return;
        _volDrag = false;
        VolTrack.ReleaseMouseCapture();
        SetVolumeFromMouse(e);
        e.Handled = true;
        // If the pointer was dragged outside the notch, let it collapse now.
        if (!Notch.IsMouseOver) { _leaveTimer.Stop(); _leaveTimer.Start(); }
    }

    void VolIcon_Click(object sender, RoutedEventArgs e)
    {
        var (_, muted) = SpotifyVolume.Read();
        SpotifyVolume.SetMute(!muted);
        RefreshVolume();
    }

    void Notch_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_mode != Mode.Expanded) return;
        var (v, _) = SpotifyVolume.Read();
        if (v < 0) return;
        v = Math.Clamp(v + e.Delta / 120.0 * 0.05, 0, 1);
        SpotifyVolume.Set(v);
        SetVolumeUi(v, false);
        e.Handled = true;
    }

    async void Prev_Click(object sender, RoutedEventArgs e) { if (_session != null) await _session.TrySkipPreviousAsync(); }
    async void PlayPause_Click(object sender, RoutedEventArgs e) { if (_session != null) await _session.TryTogglePlayPauseAsync(); }
    async void Next_Click(object sender, RoutedEventArgs e) { if (_session != null) await _session.TrySkipNextAsync(); }

    void Notch_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_settings.Hidden) return;
        // Double-click to bring a hidden notch back (a single stray click does nothing).
        // Timed by hand: WPF's ClickCount is unreliable on this no-activate tool window.
        long now = Environment.TickCount64;
        var pos = e.GetPosition(this);
        if (now - _lastClickTick <= GetDoubleClickTime() && (pos - _lastClickPos).Length < 10)
        {
            _lastClickTick = 0;
            SetHidden(false);
        }
        else
        {
            _lastClickTick = now;
            _lastClickPos = pos;
        }
    }

    long _lastClickTick;
    Point _lastClickPos;
    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();

    void Hide_Click(object sender, RoutedEventArgs e) => SetHidden(!_settings.Hidden);

    void SetHidden(bool hidden)
    {
        _leaveTimer.Stop();
        _hover = !hidden && Notch.IsMouseOver;
        _settings.Hidden = hidden;
        _settings.Save();
        ApplyMode(force: true);
    }

    // ---- Settings ---------------------------------------------------------

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsWindow != null) { _settingsWindow.Activate(); return; }

        _settingsWindow = new SettingsWindow(_settings, PreviewSize, () =>
        {
            CheckAnimationMenu();
            PreviewSize(false);
            ReplayLine();
        }, ApplyColors);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _preview = null;
            _peakExpanded = _peakCompact = 0;
            _settings.Save();
            if (!_hasTrack)
            {
                TitleText.Text = ArtistText.Text = "";
                LyricAnimator.SetPlain(MiniLine, "");
                LyricAnimator.SetPlain(CurrLine, "");
            }
            _lastSig = -99;
            ApplyMode(force: true);
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
        PreviewSize(false);
    }

    /// <summary>Shows the state being resized so changes are visible live.</summary>
    void PreviewSize(bool expanded)
    {
        _preview = expanded ? Mode.Expanded : Mode.Compact;
        _peakExpanded = _peakCompact = 0;
        if (!_hasTrack)
        {
            TitleText.Text = "Song title";
            ArtistText.Text = "Artist";
            LyricAnimator.SetPlain(MiniLine, "Your lyrics appear here");
            LyricAnimator.SetPlain(CurrLine, "Your lyrics appear here");
        }
        FitWindow();
        ApplyMode(force: true, ms: 80);
    }

    /// <summary>Resizes the transparent host window to fit the notch and keeps it centered.</summary>
    void FitWindow()
    {
        NotchScale.ScaleX = NotchScale.ScaleY = _settings.Scale;
        Width = Math.Max(_settings.CompactWidth, _settings.ExpandedWidth) * _settings.Scale + 80;
        Height = Math.Min(SystemParameters.PrimaryScreenHeight,
            Math.Max(MaxNotchHeight, Math.Max(_settings.CompactHeight, _settings.ExpandedHeight)) * _settings.Scale + 60);
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
    }

    void Quit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    // ---- Start with Windows ----------------------------------------------

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool IsStartupEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("NekNotch") != null;
    }

    void Startup_Click(object sender, RoutedEventArgs e)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (k == null) return;
        if (StartupItem.IsChecked == true)
            k.SetValue("NekNotch", $"\"{Environment.ProcessPath}\"");
        else
            k.DeleteValue("NekNotch", false);
    }
}
