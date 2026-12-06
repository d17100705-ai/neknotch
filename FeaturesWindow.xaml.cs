using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NekNotch;

public partial class FeaturesWindow : Window
{
    readonly MainWindow _host;
    readonly AppSettings _s;
    readonly List<Action> _refreshers = new();
    bool _loading = true; // set before InitializeComponent so early slider events are ignored

    static readonly string[] Swatches =
        { "#FFFFFF", "#1ED760", "#4FD8FF", "#FF6BB5", "#FFD93D", "#FF9F43", "#B28DFF", "#FF5A5A" };

    static readonly (string Name, string Colors)[] Palettes =
    {
        ("Rainbow", AppSettings.DefaultRainbow),
        ("Sunset", "#FF5F6D,#FFC371,#FF9966"),
        ("Ocean", "#00C6FF,#0072FF,#7F5BFF"),
        ("Neon", "#FF2BD6,#4FD8FF,#1ED760"),
        ("Candy", "#FF6BB5,#B28DFF,#4FD8FF"),
    };

    public FeaturesWindow(MainWindow host, AppSettings settings)
    {
        _host = host;
        _s = settings;
        InitializeComponent();

        AddColorRow("Side light color", "Color of the glow around the notch",
            () => _s.SideLightColor, c => _s.SideLightColor = c, LightRows);

        AddColorRow("Karaoke fill", "Color that fills the line as it is sung",
            () => _s.KaraokeColor, c => _s.KaraokeColor = c);
        AddColorRow("Glow", "Color of the Glow animation",
            () => _s.GlowColor, c => _s.GlowColor = c);
        AddColorRow("Shimmer highlight", "Color of the band that sweeps across the text",
            () => _s.ShimmerColor, c => _s.ShimmerColor = c);
        AddColorRow("Neon / Glitch", "Color of the Neon flicker and Glitch flash",
            () => _s.NeonColor, c => _s.NeonColor = c);
        AddPaletteRow();

        LoadValues();
    }

    void LoadValues()
    {
        _loading = true;
        CpuBox.IsChecked = _s.ShowCpu;
        RamBox.IsChecked = _s.ShowRam;
        GpuBox.IsChecked = _s.ShowGpu;
        BatBox.IsChecked = _s.ShowBattery;
        LightSlider.Value = _s.SideLightIntensity;
        LightText.Text = $"Brightness {_s.SideLightIntensity}%";
        LightSyncBox.IsChecked = _s.SideLightSync;
        LightAnimBox.SelectedIndex = (int)_s.SideLightAnimation;
        LightAnimBox.IsEnabled = !_s.SideLightSync;
        AlertBox.IsChecked = _s.LowBatteryAlert;
        MsgBox.IsChecked = _s.MessageAlerts;
        AllAppsBox.IsChecked = _s.AllNotifications;
        ThresholdSlider.Value = _s.LowBatteryThreshold;
        ThresholdSlider.IsEnabled = _s.LowBatteryAlert;
        AutoUpdateBox.IsChecked = _s.AutoCheckUpdates;
        foreach (var r in _refreshers) r();
        UpdateLabels();
        RefreshUpdateUi();
        _loading = false;
    }

    // ---- Info / battery ------------------------------------------------------

    void Stat_Click(object sender, RoutedEventArgs e)
    {
        _s.ShowCpu = CpuBox.IsChecked == true;
        _s.ShowRam = RamBox.IsChecked == true;
        _s.ShowGpu = GpuBox.IsChecked == true;
        _s.ShowBattery = BatBox.IsChecked == true;
        _host.ExtrasChanged(showExpanded: true);
    }

    void Lights_Click(object sender, RoutedEventArgs e)
    {
        _s.SideLightSync = LightSyncBox.IsChecked == true;
        LightAnimBox.IsEnabled = !_s.SideLightSync;
        _host.ExtrasChanged();
    }

    void LightAnim_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LightAnimBox.SelectedIndex < 0) return;
        _s.SideLightAnimation = (LightAnim)LightAnimBox.SelectedIndex;
        _host.ExtrasChanged();
    }

    void LightLevel_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.SideLightIntensity = (int)LightSlider.Value;
        LightText.Text = $"Brightness {_s.SideLightIntensity}%";
        _host.ExtrasChanged();
    }

    void Msg_Click(object sender, RoutedEventArgs e) => _s.MessageAlerts = MsgBox.IsChecked == true;

    void AllApps_Click(object sender, RoutedEventArgs e) => _s.AllNotifications = AllAppsBox.IsChecked == true;

    void TestMsg_Click(object sender, RoutedEventArgs e) => _host.TestMessage();

    void Alert_Click(object sender, RoutedEventArgs e)
    {
        _s.LowBatteryAlert = AlertBox.IsChecked == true;
        ThresholdSlider.IsEnabled = _s.LowBatteryAlert;
    }

    void Threshold_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.LowBatteryThreshold = (int)ThresholdSlider.Value;
        UpdateLabels();
    }

    void UpdateLabels() => ThresholdText.Text = $"Warn at {_s.LowBatteryThreshold}%";

    void TestAlert_Click(object sender, RoutedEventArgs e) => _host.TestAlert();

    // ---- Animation colours ---------------------------------------------------

    static Brush BrushOf(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return Brushes.Transparent; }
    }

    void AddColorRow(string label, string hint, Func<string> get, Action<string> set, Panel? into = null)
    {
        var header = new DockPanel { Margin = new Thickness(0, 10, 0, 4), ToolTip = hint };
        var hex = new TextBox
        {
            Width = 82, Text = get(), Margin = new Thickness(8, 0, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var chip = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Background = BrushOf(get())
        };
        DockPanel.SetDock(hex, Dock.Right);
        DockPanel.SetDock(chip, Dock.Right);
        header.Children.Add(hex);
        header.Children.Add(chip);
        header.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });

        hex.TextChanged += (_, _) =>
        {
            if (_loading || !AppSettings.IsHex(hex.Text)) return;
            set(hex.Text);
            chip.Background = BrushOf(hex.Text);
            _host.ExtrasChanged(replay: true);
        };

        var swatches = new WrapPanel();
        foreach (var c in Swatches)
        {
            var b = new Button
            {
                Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 0), ToolTip = c,
                Cursor = Cursors.Hand, Background = BrushOf(c), BorderBrush = Brushes.Gray
            };
            b.Click += (_, _) => hex.Text = c;
            swatches.Children.Add(b);
        }

        (into ?? ColorRows).Children.Add(header);
        (into ?? ColorRows).Children.Add(swatches);

        _refreshers.Add(() =>
        {
            hex.Text = get();
            chip.Background = BrushOf(get());
        });
    }

    void AddPaletteRow()
    {
        var header = new DockPanel { Margin = new Thickness(0, 14, 0, 4), ToolTip = "Colors the Rainbow animation cycles through" };
        header.Children.Add(new TextBlock { Text = "Rainbow palette", VerticalAlignment = VerticalAlignment.Center });
        ColorRows.Children.Add(header);

        var box = new TextBox { Text = _s.RainbowColors, Margin = new Thickness(0, 0, 0, 6) };
        var bar = new Border { Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 6) };

        void Preview()
        {
            if (!AppSettings.IsPalette(box.Text)) { bar.Background = Brushes.Transparent; return; }
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            var colors = box.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < colors.Length; i++)
                g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]),
                    i / (double)(colors.Length - 1)));
            bar.Background = g;
        }

        box.TextChanged += (_, _) =>
        {
            Preview();
            if (_loading || !AppSettings.IsPalette(box.Text)) return;
            _s.RainbowColors = string.Join(",", box.Text.Split(',',
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            _host.ExtrasChanged(replay: true);
        };

        var presets = new WrapPanel();
        foreach (var (name, colors) in Palettes)
        {
            var b = new Button { Content = name, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) => box.Text = colors;
            presets.Children.Add(b);
        }

        ColorRows.Children.Add(box);
        ColorRows.Children.Add(bar);
        ColorRows.Children.Add(presets);
        ColorRows.Children.Add(new TextBlock
        {
            Text = "Two or more #RRGGBB colors separated by commas.", Foreground = Brushes.Gray,
            FontSize = 11, Margin = new Thickness(0, 4, 0, 0)
        });

        Preview();
        _refreshers.Add(() => box.Text = _s.RainbowColors);
    }

    void ResetColors_Click(object sender, RoutedEventArgs e)
    {
        var d = new AppSettings();
        _s.KaraokeColor = d.KaraokeColor;
        _s.GlowColor = d.GlowColor;
        _s.ShimmerColor = d.ShimmerColor;
        _s.NeonColor = d.NeonColor;
        _s.RainbowColors = d.RainbowColors;
        foreach (var r in _refreshers) r();
        _host.ExtrasChanged(replay: true);
    }

    // ---- Updates ------------------------------------------------------------

    void RefreshUpdateUi()
    {
        VersionText.Text = $"Installed: v{UpdateChecker.Fmt(UpdateChecker.Current)}";
        StatusText.Text = _host.UpdateStatus;
        var info = _host.PendingUpdate;
        InstallBtn.Visibility = info != null ? Visibility.Visible : Visibility.Collapsed;
        if (info != null) InstallBtn.Content = $"Install v{UpdateChecker.Fmt(info.Version)}";
    }

    void AutoUpdate_Click(object sender, RoutedEventArgs e) => _s.AutoCheckUpdates = AutoUpdateBox.IsChecked == true;

    async void Check_Click(object sender, RoutedEventArgs e)
    {
        CheckBtn.IsEnabled = false;
        StatusText.Text = "Checking…";
        await _host.CheckUpdateAsync(manual: true);
        RefreshUpdateUi();
        CheckBtn.IsEnabled = true;
    }

    async void Install_Click(object sender, RoutedEventArgs e)
    {
        InstallBtn.IsEnabled = false;
        await _host.InstallUpdateAsync();
        InstallBtn.IsEnabled = true;
        RefreshUpdateUi();
    }

    void Done_Click(object sender, RoutedEventArgs e) => Close();
}
