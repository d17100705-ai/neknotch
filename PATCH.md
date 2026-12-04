# Applying the update

## 1. Copy the files into the repo root (next to `MainWindow.xaml.cs`)

| File | What to do |
|---|---|
| `AppSettings.cs` | **replace** |
| `LyricAnimator.cs` | **replace** |
| `MainWindow.xaml` | **replace** |
| `SystemStats.cs` | new |
| `UpdateChecker.cs` | new |
| `MainWindow.Extras.cs` | new |
| `FeaturesWindow.xaml` | new |
| `FeaturesWindow.xaml.cs` | new |

`SettingsWindow.xaml(.cs)` is **not touched**.

## 2. Add one NuGet package to `NekNotch.csproj`

GPU % reads the same "GPU Engine" counters Task Manager uses, which needs this package:

```xml
<ItemGroup>
  <PackageReference Include="System.Diagnostics.PerformanceCounter" Version="8.0.0" />
</ItemGroup>
```

Also set the version in the same csproj so the updater knows what is installed:

```xml
<PropertyGroup>
  <Version>1.0.0</Version>
</PropertyGroup>
```

Bump it every release (it must match the release tag, e.g. `1.1.0` ↔ tag `v1.1.0`).

## 3. Edit `MainWindow.xaml.cs` (6 small edits)

**A. Add two modes to the enum**

```csharp
// before
enum Mode { Idle, Compact, Expanded, Hidden, Peek }
// after
enum Mode { Idle, Compact, Expanded, Hidden, Peek, Stats, Alert }
```

**B. `Window_Loaded`: call `InitExtras()` right after `ApplyColors();`**

```csharp
    ApplyColors();
    InitExtras();          // <-- add
    ApplyMode(force: true);
```

**C. End of `ApplyColors()`: add one line after `Resources["IconFg"] = chrome;`**

```csharp
    Resources["IconFg"] = chrome;
    ApplyExtrasColors(chrome.Color);   // <-- add
}
```

**D. `ApplyMode`: replace the mode selection and add one call**

```csharp
// before
Mode m = _preview ??
    (_settings.Hidden ? (_hover ? Mode.Peek : Mode.Hidden)
    : (_hover && _hasTrack) ? Mode.Expanded
    : (_hasTrack && _playing) ? Mode.Compact
    : Mode.Idle);

// after
Mode m = _preview ??
    (_alertActive ? Mode.Alert
    : _settings.Hidden ? (_hover ? Mode.Peek : Mode.Hidden)
    : (_hover && _hasTrack) ? Mode.Expanded
    : (_hover && AnyStat) ? Mode.Stats
    : (_hasTrack && _playing) ? Mode.Compact
    : Mode.Idle);
```

and right after the line `Anim(VolumeRow, OpacityProperty, m == Mode.Expanded ? 1 : 0, 250);` add:

```csharp
    ApplyExtrasMode(m);    // <-- add
```

**E. `TargetSize`: make room for the stats row and add the two new sizes**

In `case Mode.Expanded`, change `+ VolumeRow.Height` to:

```csharp
                + VolumeRow.Height + (AnyStat ? StatsText.Height : 0)
```

and add these cases just above `case Mode.Hidden:`:

```csharp
        case Mode.Stats:
            return (340, 46);

        case Mode.Alert:
            return (340, 48);

```

**F. Nothing else.** The context-menu items and the update button are already wired in the new `MainWindow.xaml` (`Update_Click`, `Features_Click` live in `MainWindow.Extras.cs`).

## 4. Publishing an update (so the Update button appears)

1. Bump `<Version>` in the csproj, build the installer.
2. On GitHub: **Releases → Draft a new release**, tag `v1.1.0` (higher than the installed version).
3. Attach `NekNotch-Setup-1.1.0.exe` to the release.

Running copies check 5 s after launch and every 6 h. When a newer tag exists, the notch pops a green
"Update available" message, the ⬇ button appears in the hover controls, and the right-click menu gets an
"Update to v1.1.0" item. Clicking it downloads the installer (progress shown in the notch), launches it and quits the app.
