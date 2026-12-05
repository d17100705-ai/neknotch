@echo off
echo Closing Nek Notch if it is running...
taskkill /f /im NekNotch.exe >nul 2>&1

echo Building Nek Notch...
dotnet publish NekNotch.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
if errorlevel 1 goto fail

echo Making installer...
set ISCC=
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe" set ISCC="%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 7\ISCC.exe" set ISCC="%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe" set ISCC="%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set ISCC="%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set ISCC="%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set ISCC="%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not defined ISCC (
  echo Inno Setup was not found. Install it from https://jrsoftware.org/isdl.php
  goto fail
)

set APPVER=
for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "([xml](Get-Content NekNotch.csproj)).Project.PropertyGroup.Version | Where-Object { $_ }"`) do set APPVER=%%v
if not defined APPVER set APPVER=1.0.0
echo Version: %APPVER%

%ISCC% /DMyAppVersion=%APPVER% installer\NekNotch.iss
if errorlevel 1 goto fail

echo.
echo Done! Your installer is in the installer-output folder.
explorer installer-output
pause
exit /b 0

:fail
echo.
echo Something went wrong - see the messages above.
pause
exit /b 1
