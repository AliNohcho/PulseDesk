using System;
using System.Runtime.InteropServices;
using PulseDesk.Models;

namespace PulseDesk.Services
{
    public class AudioControlService : IDisposable
    {
        private const uint CLSCTX_ALL = 23;
        private const uint STGM_READ = 0;
        private static readonly Guid IidAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

        private IMMDeviceEnumerator _enumerator;
        private IMMDevice _cachedDevice;
        private IAudioEndpointVolume _cachedVol;
        private string _cachedDeviceId;
        private string _cachedDeviceName = null;
        private DateTime _lastEndpointCheckUtc = DateTime.MinValue;
        private bool _disposed;

        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject
        {
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
            [PreserveSig]
            int RegisterEndpointNotificationCallback(IntPtr pClient);
            [PreserveSig]
            int UnregisterEndpointNotificationCallback(IntPtr pClient);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig]
            int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig]
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig]
            int GetState(out uint pdwState);
        }

        [ComImport]
        [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig]
            int GetCount(out uint cProps);
            [PreserveSig]
            int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig]
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
            [PreserveSig]
            int SetValue(ref PROPERTYKEY key, ref PROPVARIANT propvar);
            [PreserveSig]
            int Commit();
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig]
            int RegisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig]
            int UnregisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig]
            int GetChannelCount(out uint pnChannelCount);
            [PreserveSig]
            int SetMasterVolumeLevel(float fLevelDB, [MarshalAs(UnmanagedType.LPStruct)] Guid pguidEventContext);
            [PreserveSig]
            int SetMasterVolumeLevelScalar(float fLevel, [MarshalAs(UnmanagedType.LPStruct)] Guid pguidEventContext);
            [PreserveSig]
            int GetMasterVolumeLevel(out float pfLevelDB);
            [PreserveSig]
            int GetMasterVolumeLevelScalar(out float pfLevel);
            [PreserveSig]
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, [MarshalAs(UnmanagedType.LPStruct)] Guid pguidEventContext);
            [PreserveSig]
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, [MarshalAs(UnmanagedType.LPStruct)] Guid pguidEventContext);
            [PreserveSig]
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            [PreserveSig]
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            [PreserveSig]
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, [MarshalAs(UnmanagedType.LPStruct)] Guid pguidEventContext);
            [PreserveSig]
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public IntPtr p;
            public IntPtr p2;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private const byte VK_MEDIA_NEXT_TRACK = 0xB0;
        private const byte VK_MEDIA_PREV_TRACK = 0xB1;
        private const byte VK_MEDIA_PLAY_PAUSE = 0xB3;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        private bool EnsureActiveEndpoint(bool verifyDefaultChanged)
        {
            if (_disposed) return false;

            try
            {
                if (_enumerator == null)
                    _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

                var now = DateTime.UtcNow;
                bool needReacquire = _cachedDevice == null || _cachedVol == null;
                if (!needReacquire && (verifyDefaultChanged || (now - _lastEndpointCheckUtc).TotalSeconds >= 5.0))
                {
                    _lastEndpointCheckUtc = now;
                    IMMDevice latest = null;
                    try
                    {
                        if (_enumerator.GetDefaultAudioEndpoint(0, 1, out latest) == 0 && latest != null)
                        {
                            string latestId = null;
                            if (latest.GetId(out latestId) == 0 && !string.Equals(latestId, _cachedDeviceId, StringComparison.Ordinal))
                                needReacquire = true;
                        }
                        else
                        {
                            needReacquire = true;
                        }
                    }
                    finally
                    {
                        if (latest != null) Marshal.ReleaseComObject(latest);
                    }
                }

                if (!needReacquire)
                    return true;

                ReleaseEndpointCache();
                if (_enumerator.GetDefaultAudioEndpoint(0, 1, out _cachedDevice) != 0 || _cachedDevice == null)
                    return false;

                _cachedDevice.GetId(out _cachedDeviceId);
                _cachedDeviceName = ReadFriendlyName(_cachedDevice);
                _lastEndpointCheckUtc = now;

                Guid volIid = IidAudioEndpointVolume;
                object volObj;
                if (_cachedDevice.Activate(ref volIid, CLSCTX_ALL, IntPtr.Zero, out volObj) == 0 && volObj != null)
                {
                    _cachedVol = (IAudioEndpointVolume)volObj;
                    return true;
                }
            }
            catch
            {
                ReleaseEndpointCache();
            }

            return false;
        }

        private void ReleaseEndpointCache()
        {
            if (_cachedVol != null)
            {
                try { Marshal.ReleaseComObject(_cachedVol); } catch { }
                _cachedVol = null;
            }
            if (_cachedDevice != null)
            {
                try { Marshal.ReleaseComObject(_cachedDevice); } catch { }
                _cachedDevice = null;
            }
            _cachedDeviceId = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseEndpointCache();
            if (_enumerator != null)
            {
                try { Marshal.ReleaseComObject(_enumerator); } catch { }
                _enumerator = null;
            }
        }

        public AudioState GetState()
        {
            var state = new AudioState();
            for (int retry = 0; retry < 2; retry++)
            {
                try
                {
                    if (!EnsureActiveEndpoint(retry > 0))
                        return state;

                    float level;
                    bool muted;
                    if (_cachedVol.GetMasterVolumeLevelScalar(out level) == 0 &&
                        _cachedVol.GetMute(out muted) == 0)
                    {
                        state.IsAvailable = true;
                        state.DeviceName = _cachedDeviceName;
                        state.VolumePercent = (int)Math.Round(level * 100.0);
                        if (state.VolumePercent < 0) state.VolumePercent = 0;
                        if (state.VolumePercent > 100) state.VolumePercent = 100;
                        state.IsMuted = muted;
                        return state;
                    }
                    ReleaseEndpointCache();
                }
                catch
                {
                    ReleaseEndpointCache();
                }
            }
            return state;
        }

        public void SetVolumePercent(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;

            try
            {
                if (!EnsureActiveEndpoint(true)) return;
                _cachedVol.SetMasterVolumeLevelScalar(percent / 100.0f, Guid.Empty);
                if (percent > 0)
                {
                    bool muted;
                    if (_cachedVol.GetMute(out muted) == 0 && muted)
                        _cachedVol.SetMute(false, Guid.Empty);
                }
            }
            catch
            {
                ReleaseEndpointCache();
            }
        }

        public bool ToggleMute()
        {
            bool newMute = false;
            try
            {
                if (!EnsureActiveEndpoint(true)) return false;
                bool muted;
                if (_cachedVol.GetMute(out muted) == 0)
                {
                    newMute = !muted;
                    _cachedVol.SetMute(newMute, Guid.Empty);
                }
            }
            catch
            {
                ReleaseEndpointCache();
            }
            return newMute;
        }

        public void MediaPrevious() { SendMediaKey(VK_MEDIA_PREV_TRACK); }
        public void MediaPlayPause() { SendMediaKey(VK_MEDIA_PLAY_PAUSE); }
        public void MediaNext() { SendMediaKey(VK_MEDIA_NEXT_TRACK); }

        private static void SendMediaKey(byte vk)
        {
            try
            {
                keybd_event(vk, 0, 0, UIntPtr.Zero);
                keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            catch { }
        }

        private static string ReadFriendlyName(IMMDevice device)
        {
            IPropertyStore props = null;
            try
            {
                if (device.OpenPropertyStore(STGM_READ, out props) != 0 || props == null)
                    return Loc.Get("audio_default_dev");

                // PKEY_Device_FriendlyName: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 14
                var key = new PROPERTYKEY
                {
                    fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                    pid = 14
                };

                PROPVARIANT pv;
                if (props.GetValue(ref key, out pv) == 0)
                {
                    try
                    {
                        if (pv.vt == 31 && pv.p != IntPtr.Zero) // VT_LPWSTR
                        {
                            string s = Marshal.PtrToStringUni(pv.p);
                            if (!string.IsNullOrWhiteSpace(s))
                                return s.Trim();
                        }
                    }
                    finally
                    {
                        PropVariantClear(ref pv);
                    }
                }
            }
            catch { }
            finally
            {
                if (props != null) Marshal.ReleaseComObject(props);
            }
            return Loc.Get("audio_default_dev");
        }
    }
}
