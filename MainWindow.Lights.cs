using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using NAudio.Wave;

namespace NekNotch;

/// <summary>
/// Listens to the sound going to the speakers (loopback) and measures how strong the BASS is.
/// Bass = the signal after a low-pass filter at about 140 Hz (kick drums, bass lines).
/// </summary>
internal static class BassMeter
{
    static WasapiLoopbackCapture? _cap;
    static readonly object _lock = new();
    static double _lp1, _lp2;
    static float _bassAcc, _allAcc;
    static long _blocks, _readBlocks, _retryAt;

    public static bool Running => _cap != null;

    public static void Start()
    {
        if (_cap != null || Environment.TickCount64 < _retryAt) return;
        try
        {
            var cap = new WasapiLoopbackCapture();
            cap.DataAvailable += OnData;
            cap.RecordingStopped += (_, _) =>
            {
                // e.g. the output device was changed: try again in a moment
                try { cap.Dispose(); } catch { }
                if (ReferenceEquals(_cap, cap)) _cap = null;
                _retryAt = Environment.TickCount64 + 2000;
            };
            cap.StartRecording();
            _cap = cap;
        }
        catch { _cap = null; _retryAt = Environment.TickCount64 + 3000; }
    }

    public static void Stop()
    {
        var cap = _cap; _cap = null;
        if (cap == null) return;
        try { cap.StopRecording(); } catch { }
        try { cap.Dispose(); } catch { }
    }

    static void OnData(object? sender, WaveInEventArgs e)
    {
        var fmt = ((WasapiLoopbackCapture)sender!).WaveFormat;
        int ch = Math.Max(1, fmt.Channels), bytes = fmt.BitsPerSample / 8;
        if (bytes != 4 && bytes != 2) return;
        int frame = ch * bytes, frames = e.BytesRecorded / frame;
        if (frames <= 0) return;

        double a = 1 - Math.Exp(-2 * Math.PI * 140.0 / fmt.SampleRate);
        double low = 0, all = 0;
        for (int i = 0; i < frames; i++)
        {
            double m = 0;
            int off = i * frame;
            for (int c = 0; c < ch; c++)
                m += bytes == 4 ? BitConverter.ToSingle(e.Buffer, off + c * 4)
                                : BitConverter.ToInt16(e.Buffer, off + c * 2) / 32768.0;
            m /= ch;
            _lp1 += a * (m - _lp1);      // two stages = steeper cut above ~140 Hz
            _lp2 += a * (_lp1 - _lp2);
            low += _lp2 * _lp2;
            all += m * m;
        }
        float bass = (float)Math.Sqrt(low / frames), total = (float)Math.Sqrt(all / frames);
        lock (_lock)
        {
            _bassAcc = Math.Max(_bassAcc, bass);
            _allAcc = Math.Max(_allAcc, total);
            _blocks++;
        }
    }

    static float _lastBass, _lastAll;
    static long _lastBlockAt;

    /// <summary>Strongest bass / overall level of the latest audio. Both 0 when nothing is playing.</summary>
    public static (float Bass, float All) Read()
    {
        Start();
        lock (_lock)
        {
            long now = Environment.TickCount64;
            if (_blocks != _readBlocks)
            {
                _lastBass = _bassAcc; _lastAll = _allAcc;
                _bassAcc = _allAcc = 0;
                _readBlocks = _blocks;
                _lastBlockAt = now;
            }
            else if (now - _lastBlockAt > 250) { _lastBass = _lastAll = 0; } // nothing playing
            return (_lastBass, _lastAll);
        }
    }
}

/// <summary>
/// Side lights around the notch, drawn as soft glowing blobs (no hard edges), redrawn every screen frame.
///  Synced:     a light in the middle of the bottom edge that grows with the bass; on every kick a pulse
///              splits from the middle and runs to both sides, leaving a fading tail.
///  Not synced: two glowing lights, each with a fading tail, running around the notch.
/// </summary>
public partial class MainWindow
{
    const double PulseSeconds = 0.7; // time for a pulse to reach the ends
    const int BlobCount = 90;

    sealed class Pulse { public double Age; public double Strength; }

    readonly Stopwatch _lightClock = Stopwatch.StartNew();
    readonly List<Pulse> _pulses = new();
    readonly List<System.Windows.Shapes.Ellipse> _blobs = new();
    int _blobUse;
    readonly List<Brush> _hueBrushes = new();
    readonly List<Spark> _sparks = new();
    readonly Random _rng = new();
    double _waveAt;
    sealed class Spark { public double Pos, Age, Life, Size; }
    bool _lightHooked;
    Brush? _blobBrush;
    double _lightLevel, _bassMax = 0.02, _bassAvg, _lastPulse, _lastTick, _runPos;
    double _gW, _gH, _gR, _gLen = 1, _gLo, _gHi; // _gLo.._gHi = the part of the outline under the notch

    void InitLights()
    {
        for (int i = 0; i < BlobCount; i++)
        {
            var e = new System.Windows.Shapes.Ellipse { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _blobs.Add(e);
            LightCanvas.Children.Add(e);
        }
        Closed += (_, _) => { CompositionTarget.Rendering -= OnLightFrame; BassMeter.Stop(); };
        ApplyLights();
    }

    /// <summary>Applies brightness (0 = off), colour and mode.</summary>
    internal void ApplyLights()
    {
        if (_blobs.Count == 0) return;
        double i = _settings.SideLightIntensity / 100.0;
        if (i <= 0)
        {
            if (_lightHooked) { CompositionTarget.Rendering -= OnLightFrame; _lightHooked = false; }
            BassMeter.Stop();
            LightHost.Visibility = Visibility.Collapsed;
            return;
        }

        Color col;
        try { col = (Color)ColorConverter.ConvertFromString(_settings.SideLightColor); }
        catch { col = Colors.HotPink; }
        var brush = MakeBlobBrush(col);
        _blobBrush = brush;
        if (_hueBrushes.Count == 0)
            for (int h = 0; h < 24; h++) _hueBrushes.Add(MakeBlobBrush(FromHsv(h * 15)));
        foreach (var e in _blobs) e.Fill = brush;

        LightHost.Visibility = Visibility.Visible;
        if (!_settings.SideLightSync) BassMeter.Stop();
        if (!_lightHooked)
        {
            _lastTick = _lightClock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += OnLightFrame;
            _lightHooked = true;
        }
    }

    static RadialGradientBrush MakeBlobBrush(Color col)
    {
        var hot = Color.FromRgb((byte)(col.R + (255 - col.R) * 0.45), (byte)(col.G + (255 - col.G) * 0.45),
                                (byte)(col.B + (255 - col.B) * 0.45));
        var brush = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.5), Center = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5,
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(235, hot.R, hot.G, hot.B), 0.0),
                new GradientStop(Color.FromArgb(150, col.R, col.G, col.B), 0.25),
                new GradientStop(Color.FromArgb(70,  col.R, col.G, col.B), 0.55),
                new GradientStop(Color.FromArgb(20,  col.R, col.G, col.B), 0.80),
                new GradientStop(Color.FromArgb(0,   col.R, col.G, col.B), 1.0),
            }
        };
        brush.Freeze();
        return brush;
    }

    static Color FromHsv(double hue)
    {
        double h = (hue % 360) / 60, f = h - Math.Floor(h);
        byte v = 255, p = 0, q = (byte)(255 * (1 - f)), t = (byte)(255 * f);
        return ((int)h % 6) switch
        {
            0 => Color.FromRgb(v, t, p), 1 => Color.FromRgb(q, v, p), 2 => Color.FromRgb(p, v, t),
            3 => Color.FromRgb(p, q, v), 4 => Color.FromRgb(t, p, v), _ => Color.FromRgb(v, p, q),
        };
    }

    // ---- geometry: a point at distance s along the outline (left edge down, bottom, right edge up) ----

    Point PointAt(double s)
    {
        double w = _gW, h = _gH, r = _gR;
        s = Math.Clamp(s, 0, _gLen);
        double l1 = h - r, a = Math.PI * r / 2, b = w - 2 * r;
        if (s < l1) return new Point(0, s);
        s -= l1;
        if (s < a) { double t = s / r; return new Point(r - r * Math.Cos(t), h - r + r * Math.Sin(t)); }
        s -= a;
        if (s < b) return new Point(r + s, h);
        s -= b;
        if (s < a) { double t = s / r; return new Point(w - r + r * Math.Sin(t), h - r + r * Math.Cos(t)); }
        s -= a;
        return new Point(w, Math.Max(0, h - r - s));
    }

    void Blob(double x, double y, double size, double opacity, double stretch = 1, Brush? brush = null)
    {
        if (_blobUse >= _blobs.Count || opacity <= 0.01) return;
        var e = _blobs[_blobUse++];
        e.Visibility = Visibility.Visible;
        var fill = brush ?? _blobBrush;
        if (!ReferenceEquals(e.Fill, fill)) e.Fill = fill;
        e.Width = size * stretch;
        e.Height = size;
        e.Opacity = Math.Min(1, opacity);
        Canvas.SetLeft(e, x - e.Width / 2);
        Canvas.SetTop(e, y - size / 2);
    }

    /// <summary>A light at distance s along the outline. Only the part under the notch is used, and it fades out at its two ends.</summary>
    void LightAt(double s, double size, double opacity, Brush? brush = null)
    {
        if (s < _gLo || s > _gHi) return;
        double edge = Math.Min(s - _gLo, _gHi - s) / 28.0;
        var p = PointAt(s);
        Blob(p.X, p.Y + 4, size, opacity * Math.Clamp(edge, 0, 1), 1, brush); // +4: sits mostly below the edge
    }

    void OnLightFrame(object? sender, EventArgs e)
    {
        double w = Notch.ActualWidth, h = Notch.ActualHeight;
        if (w < 20 || h < 10 || LightHost.Visibility != Visibility.Visible) return;
        double r = Math.Min(Math.Min(Notch.CornerRadius.BottomLeft, h - 1), w / 2);
        _gW = w; _gH = h; _gR = r;
        _gLen = 2 * (h - r) + (w - 2 * r) + Math.PI * r;
        _gLo = h - r;                                   // where the left side meets the bottom curve
        _gHi = _gLo + Math.PI * r + (w - 2 * r);         // where the bottom curve meets the right side

        double now = _lightClock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTick, 0.001, 0.1);
        _lastTick = now;

        double i = _settings.SideLightIntensity / 100.0;
        if (_mode == Mode.Hidden) { LightCanvas.Opacity = 0; return; }
        LightCanvas.Opacity = Math.Clamp(0.25 + 0.85 * i, 0, 1);
        double k = 0.7 + 0.6 * i; // bigger lights at higher brightness

        _blobUse = 0;
        if (_settings.SideLightSync) SyncedLights(w, h, dt, now, k);
        else AnimatedLights(dt, now, k);
        for (; _blobUse < _blobs.Count; _blobUse++) _blobs[_blobUse].Visibility = Visibility.Collapsed;
        _blobUse = 0;
    }

    /// <summary>The lights when they are not synced: one of the animations picked in the Features window.</summary>
    void AnimatedLights(double dt, double now, double k)
    {
        double span = Math.Max(1, _gHi - _gLo), w = _gW, h = _gH;
        if (_settings.SideLightAnimation != LightAnim.Wave) _pulses.Clear();
        if (_settings.SideLightAnimation != LightAnim.Sparkle) _sparks.Clear();

        switch (_settings.SideLightAnimation)
        {
            case LightAnim.Bounce:
            {
                // one light going left and right, with a tail
                double x = now * 0.4, tri = 1 - Math.Abs(2 * (x - Math.Floor(x)) - 1);
                double dir = (x - Math.Floor(x)) < 0.5 ? 1 : -1;
                double head = _gLo + tri * span;
                for (int n = 9; n >= 1; n--)
                    LightAt(head - dir * n * 7, (56 - n * 3.5) * k, 0.8 * Math.Pow(0.8, n));
                LightAt(head, 64 * k, 1);
                break;
            }
            case LightAnim.Breathing:
            {
                // the whole bottom edge fades in and out
                double lv = 0.5 + 0.5 * Math.Sin(now * 2.0);
                Blob(w / 2, h + 4, 44 * k, 0.25 + 0.7 * lv, (w * 0.95) / (44 * k));
                break;
            }
            case LightAnim.Wave:
            {
                // a pulse leaves the middle every second and splits to both sides
                if (now - _waveAt > 1.0) { _waveAt = now; _pulses.Add(new Pulse { Strength = 0.9 }); }
                double lv = Math.Max(0, 1 - (now - _waveAt) * 3);
                Blob(w / 2, h + 4, 44 * k, 0.3 + 0.6 * lv, (w * 0.5) / (44 * k));
                DrawPulses(dt, k);
                break;
            }
            case LightAnim.Sparkle:
            {
                // small lights that twinkle at random places
                for (int i = _sparks.Count - 1; i >= 0; i--)
                {
                    var sp = _sparks[i];
                    sp.Age += dt;
                    if (sp.Age >= sp.Life) { _sparks.RemoveAt(i); continue; }
                    double a = Math.Sin(Math.PI * sp.Age / sp.Life);
                    LightAt(_gLo + sp.Pos * span, sp.Size * k * (0.6 + 0.4 * a), a);
                }
                if (_sparks.Count < 12 && _rng.NextDouble() < dt * 14)
                    _sparks.Add(new Spark { Pos = _rng.NextDouble(), Age = 0, Life = 0.5 + _rng.NextDouble() * 0.7,
                                            Size = 30 + _rng.NextDouble() * 26 });
                break;
            }
            case LightAnim.Rainbow:
            {
                // colours flowing along the bottom edge
                const int n = 14;
                for (int j = 0; j < n; j++)
                {
                    double frac = (j + 0.5) / n;
                    int hue = (int)(((frac * 300 + now * 70) % 360) / 15) % 24;
                    LightAt(_gLo + frac * span, 46 * k, 0.8, _hueBrushes[hue]);
                }
                break;
            }
            default: // Running
            {
                _runPos = (_runPos + 230 * dt) % span;
                for (int j = 0; j < 2; j++)
                {
                    double head = _gLo + (_runPos + j * span / 2) % span;
                    for (int n = 9; n >= 1; n--) // tail first, so the head is drawn on top
                        LightAt(head - n * 7, (56 - n * 3.5) * k, 0.8 * Math.Pow(0.8, n));
                    LightAt(head, 60 * k, 1);
                }
                break;
            }
        }
    }

    /// <summary>Moves and draws the pulses: each one starts in the middle and runs to both sides.</summary>
    void DrawPulses(double dt, double k)
    {
        double half = (_gHi - _gLo) / 2, mid = _gLo + half;
        for (int p = _pulses.Count - 1; p >= 0; p--)
        {
            var pu = _pulses[p];
            pu.Age += dt;
            double t = pu.Age / PulseSeconds;
            if (t >= 1) { _pulses.RemoveAt(p); continue; }
            double travel = half * (1 - (1 - t) * (1 - t)); // fast start, slows toward the sides
            double fade = Math.Pow(1 - t, 0.8) * pu.Strength;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                double head = mid + dir * travel;
                for (int n = 4; n >= 1; n--)
                    LightAt(head - dir * n * 9, (46 - n * 5) * k, fade * Math.Pow(0.7, n));
                LightAt(head, 50 * k, fade);
            }
        }
    }

    void SyncedLights(double w, double h, double dt, double now, double k)
    {
        // Bass strength, scaled against the recent strongest bass (works at any volume).
        var (bass, _) = BassMeter.Read();
        _bassMax = Math.Max(0.02, Math.Max(bass, _bassMax * Math.Pow(0.8, dt)));
        double norm = bass < 0.004 ? 0 : Math.Min(1, bass / _bassMax);

        // A kick: the bass jumps clearly above its recent average.
        bool kick = bass > 0.01 && bass > _bassAvg * 1.4 + 0.003 && norm > 0.3 && now - _lastPulse > 0.17;
        _bassAvg += (bass - _bassAvg) * (1 - Math.Exp(-dt / 0.3));
        if (kick)
        {
            _lastPulse = now;
            if (_pulses.Count >= 4) _pulses.RemoveAt(0);
            _pulses.Add(new Pulse { Age = 0, Strength = Math.Clamp(0.55 + norm * 0.45, 0.55, 1) });
        }

        // quick up, smooth down
        double tau = norm > _lightLevel ? 0.03 : 0.14;
        _lightLevel += (norm - _lightLevel) * (1 - Math.Exp(-dt / tau));

        // the middle light: grows with the bass, centred on the bottom edge
        double cw = 70 + (w * 0.95 - 70) * _lightLevel;
        Blob(w / 2, h + 4, 44 * k, 0.25 + 0.75 * _lightLevel, cw / (44 * k));

        DrawPulses(dt, k);
    }
}
