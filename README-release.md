# Building the installer

## One-time
1. Install .NET 8 SDK and Inno Setup 6 (https://jrsoftware.org/isdl.php).
2. In `installer/NekNotch.iss`, replace `REPLACE-WITH-YOUR-OWN-GUID` with a new GUID and set `AppPublisher`.

## Build locally
```
dotnet publish NekNotch.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\NekNotch.iss
```
The installer appears in `installer-output\`.

## Release on GitHub (automatic)
```
git tag v1.0.0
git push origin v1.0.0
```
The workflow in `.github/workflows/release.yml` builds the installer and attaches it to a new Release.
