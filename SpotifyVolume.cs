using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NekNotch;

/// <summary>
/// Reads and sets Spotify's own volume in the Windows volume mixer (its audio session),
/// leaving every other app and the master volume untouched. No extra NuGet packages needed.
/// </summary>
public static class SpotifyVolume
{
    const string ProcessName = "spotify";

    /// <summary>Spotify's volume 0..1 and mute state. Volume is -1 if Spotify has no audio session yet.</summary>
    public static (double Volume, bool Muted) Read() =>
        Use(list =>
        {
            if (list.Count == 0) return (-1.0, false);
            list[0].GetMasterVolume(out float v);
            list[0].GetMute(out bool m);
            return ((double)v, m);
        }, (-1.0, false));

    /// <summary>Sets Spotify's volume (0..1). Raising it above zero also un-mutes.</summary>
    public static void Set(double volume) =>
        Use(list =>
        {
            var ctx = Guid.Empty;
            volume = Math.Clamp(volume, 0, 1);
            foreach (var s in list)
            {
                s.SetMasterVolume((float)volume, ref ctx);
                if (volume > 0) s.SetMute(false, ref ctx);
            }
            return true;
        }, false);

    public static void SetMute(bool mute) =>
        Use(list =>
        {
            var ctx = Guid.Empty;
            foreach (var s in list) s.SetMute(mute, ref ctx);
            return true;
        }, false);

    // Spotify can own several audio sessions (one per process), and the output device can change,
    // so look the sessions up fresh every time.
    static T Use<T>(Func<List<ISimpleAudioVolume>, T> action, T fallback)
    {
        var toRelease = new List<object>();
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            toRelease.Add(en);
            en.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var dev);
            toRelease.Add(dev);

            var iid = typeof(IAudioSessionManager2).GUID;
            dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var mgrObj);
            toRelease.Add(mgrObj);
            var mgr = (IAudioSessionManager2)mgrObj;

            mgr.GetSessionEnumerator(out var sessions);
            toRelease.Add(sessions);
            sessions.GetCount(out int count);

            var spotify = new List<ISimpleAudioVolume>();
            for (int i = 0; i < count; i++)
            {
                sessions.GetSession(i, out var ctl);
                toRelease.Add(ctl);
                try
                {
                    ((IAudioSessionControl2)ctl).GetProcessId(out uint pid);
                    if (pid == 0) continue;
                    using var proc = Process.GetProcessById((int)pid);
                    if (proc.ProcessName.Equals(ProcessName, StringComparison.OrdinalIgnoreCase))
                        spotify.Add((ISimpleAudioVolume)ctl);
                }
                catch { /* process ended, or not accessible: skip */ }
            }
            return action(spotify);
        }
        catch { return fallback; }
        finally
        {
            foreach (var o in toRelease)
                if (Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }
    }
}

// ---- COM interop declarations (vtable order matters) -----------------------

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorComObject { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    void RegisterEndpointNotificationCallback(IntPtr client);
    void UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
        [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    void OpenPropertyStore(int access, out IntPtr properties);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetState(out int state);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    // IAudioSessionManager
    void GetAudioSessionControl(ref Guid sessionGuid, uint flags, out IntPtr control);
    void GetSimpleAudioVolume(ref Guid sessionGuid, uint flags, out IntPtr volume);
    // IAudioSessionManager2
    void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    void RegisterSessionNotification(IntPtr notification);
    void UnregisterSessionNotification(IntPtr notification);
    void RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr notification);
    void UnregisterDuckNotification(IntPtr notification);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    void GetCount(out int count);
    void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    // IAudioSessionControl
    void GetState(out int state);
    void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);
    void GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
    void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid eventContext);
    void GetGroupingParam(out Guid groupingParam);
    void SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);
    void RegisterAudioSessionNotification(IntPtr notification);
    void UnregisterAudioSessionNotification(IntPtr notification);
    // IAudioSessionControl2
    void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetProcessId(out uint processId);
    [PreserveSig] int IsSystemSoundsSession();
    void SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    void SetMasterVolume(float level, ref Guid eventContext);
    void GetMasterVolume(out float level);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}
