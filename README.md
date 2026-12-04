# Nek Notch

Nek Notch turns the top of your Windows screen into a notch that shows the lyrics of the song you're playing on Spotify, with a built-in volume slider.

<!-- Add a screenshot: drag an image into this file on GitHub, or use ![Nek Notch](screenshot.png) -->

## Requirements

- Windows 10 or Windows 11
- The Spotify **desktop app** (not the web player)

## Download

1. Go to the [Releases](../../releases) page.
2. Download `NekNotch-Setup-1.0.0.exe`.
3. Run it and follow the setup.

### "Windows protected your PC" warning

The installer isn't code-signed, so Windows SmartScreen may show a blue warning. This is normal for unsigned apps. Click **More info** → **Run anyway**.

## Features

- Notch overlay at the top of the screen
- Live lyrics for the current Spotify track
- Volume slider

## Uninstall

Settings → Apps → Nek Notch → Uninstall.

## Building from source

1. Install the .NET SDK used by the project and [Inno Setup](https://jrsoftware.org/isinfo.php).
2. Run `build-installer.bat`.
3. The installer appears in `installer-output`.

## License

MIT. See [LICENSE](LICENSE).
