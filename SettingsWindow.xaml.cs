using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NekNotch;

public partial class SettingsWindow : Window
{
    readonly AppSettings _settings;
    readonly Action<bool> _preview;
    readonly Action _animate;
    readonly Action _colors;
    bool _loading = true;

    public SettingsWindow(AppSettings settings, Action<bool> preview, Action animate, Action colors)
    {
        _settings = settings;
        _preview = preview;
        _animate = animate;
        _colors = colors;
        InitializeComponent();
        foreach (var a in Enum.GetValues<LyricAnimation>()) AnimationBox.Items.Add(LyricAnimator.Label(a));
        BuildSwatches(NotchSwatches, new[] { "#000000", "#1C1C1E", "#0B1B3A", "#3B1A6B", "#0F3D2A", "#5A0F1F", "#7A3E00", "#F2F2F2" },
            c => { _settings.NotchColor = c; NotchHex.Text = c; });
        BuildSwatches(LyricSwatches, new[] { "#FFFFFF", "#1ED760", "#4FD8FF", "#FF6BB5", "#FFD93D", "#FF9F43", "#B28DFF", "#000000" },
            c => { _settings.LyricColor = c; LyricHex.Text = c; });
        LoadValues();
    }

    void BuildSwatches(WrapPanel panel, string[] colors, Action<string> pick)
    {
        foreach (var c in colors)
        {
            var b = new Button
            {
                Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 6), ToolTip = c, Cursor = Cursors.Hand,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)),
                BorderBrush = Brushes.Gray,
            };
            b.Click += (_, _) => pick(c);
            panel.Children.Add(b);
        }
    }

    void NotchHex_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading || !AppSettings.IsHex(NotchHex.Text)) return;
        _settings.NotchColor = NotchHex.Text;
        _colors();
    }

    void LyricHex_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading || !AppSettings.IsHex(LyricHex.Text)) return;
        _settings.LyricColor = LyricHex.Text;
        _colors();
    }

    void LoadValues()
    {
        _loading = true;
        AnimationBox.SelectedIndex = (int)_settings.Animation;
        NotchHex.Text = _settings.NotchColor;
        LyricHex.Text = _settings.LyricColor;
        ScaleSlider.Value = _settings.Scale;
        CompactWidthSlider.Value = _settings.CompactWidth;
        CompactHeightSlider.Value = _settings.CompactHeight;
        ExpandedWidthSlider.Value = _settings.ExpandedWidth;
        ExpandedHeightSlider.Value = _settings.ExpandedHeight;
        _loading = false;
        UpdateLabels();
    }

    public void SyncAnimation()
    {
        _loading = true;
        AnimationBox.SelectedIndex = (int)_settings.Animation;
        _loading = false;
    }

    void Animation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AnimationBox.SelectedIndex < 0) return;
        _settings.Animation = (LyricAnimation)AnimationBox.SelectedIndex;
        _animate();
    }

    void Replay_Click(object sender, RoutedEventArgs e) => _animate();

    void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // Setting Minimum during XAML load raises this before all sliders exist.
        if (_loading) return;
        _settings.Scale = ScaleSlider.Value;
        _settings.CompactWidth = CompactWidthSlider.Value;
        _settings.CompactHeight = CompactHeightSlider.Value;
        _settings.ExpandedWidth = ExpandedWidthSlider.Value;
        _settings.ExpandedHeight = ExpandedHeightSlider.Value;
        UpdateLabels();
        _preview((string)((Slider)sender).Tag == "Expanded");
    }

    void UpdateLabels()
    {
        ScaleValue.Text = string.Format("{0:P0}", _settings.Scale);
        CompactWidthValue.Text = string.Format("{0:0}", _settings.CompactWidth);
        CompactHeightValue.Text = string.Format("{0:0}", _settings.CompactHeight);
        ExpandedWidthValue.Text = string.Format("{0:0}", _settings.ExpandedWidth);
        ExpandedHeightValue.Text = string.Format("{0:0}", _settings.ExpandedHeight);
    }

    void Reset_Click(object sender, RoutedEventArgs e)
    {
        var d = new AppSettings();
        _settings.Scale = d.Scale;
        _settings.CompactWidth = d.CompactWidth;
        _settings.CompactHeight = d.CompactHeight;
        _settings.ExpandedWidth = d.ExpandedWidth;
        _settings.ExpandedHeight = d.ExpandedHeight;
        _settings.Animation = d.Animation;
        _settings.NotchColor = d.NotchColor;
        _settings.LyricColor = d.LyricColor;
        LoadValues();
        _colors();
        _animate();
    }

    void Done_Click(object sender, RoutedEventArgs e) => Close();
}
