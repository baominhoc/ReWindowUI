using System;
using System.Runtime.InteropServices;

namespace ReWindow
{
    // Speak to the default Windows playback endpoint only. No audio capture.
    internal interface IPlayback
    {
        int Level {get;}
        bool Muted {get;}
        bool Ready {get;}
        void Update(int? level=null,bool toggle=false);
    }

    internal sealed class Sound : IPlayback
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class Devices { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices {
            void EnumAudioEndpoints(int data, uint mask,out IntPtr result);
            void GetDefaultAudioEndpoint(int data, int role, out IDevice result);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid iid,uint context,IntPtr param,[MarshalAs(UnmanagedType.IUnknown)] out object result);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume {
            void RegisterControlChangeNotify(IntPtr client);
            void UnregisterControlChangeNotify(IntPtr client);
            void GetChannelCount(out uint channels);
            void SetMasterVolumeLevel(float db,ref Guid context);
            void SetMasterVolumeLevelScalar(float value,ref Guid context);
            void GetMasterVolumeLevel(out float db);
            void GetMasterVolumeLevelScalar(out float value);
            void SetChannelVolumeLevel(uint channel,float db,ref Guid context);
            void SetChannelVolumeLevelScalar(uint channel,float value,ref Guid context);
            void GetChannelVolumeLevel(uint channel,out float db);
            void GetChannelVolumeLevelScalar(uint channel,out float value);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute,ref Guid context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
        public int Level {get;private set;}
        public bool Muted {get;private set;}
        public bool Ready {get;private set;}

        // Query the mute flag only. No audio stream or recording client is opened.
        internal static bool? DefaultMicMuted()
        {
            IDevices devices=null;
            IDevice device=null;
            object endpoint=null;
            try {
                devices=(IDevices)new Devices();
                devices.GetDefaultAudioEndpoint(1,1,out device);
                var id=typeof(IVolume).GUID;
                device.Activate(ref id,23,IntPtr.Zero,out endpoint);
                bool muted;
                ((IVolume)endpoint).GetMute(out muted);
                return muted;
            } catch(COMException) {return null;}
              catch(InvalidCastException) {return null;}
            finally {
                if(endpoint!=null) Marshal.ReleaseComObject(endpoint);
                if(device!=null) Marshal.ReleaseComObject(device);
                if(devices!=null) Marshal.ReleaseComObject(devices);
            }
        }

        // Refresh the endpoint on demand so disconnecting a headset is safe.
        public void Update(int? level=null,bool toggle=false)
        {
            IDevices devices=null;
            IDevice device=null;
            object endpoint=null;
            try {
                devices=(IDevices)new Devices();
                devices.GetDefaultAudioEndpoint(0,1,out device);
                var id=typeof(IVolume).GUID;
                device.Activate(ref id,23,IntPtr.Zero,out endpoint);
                var volume=(IVolume)endpoint;
                float amount;
                Guid context=Guid.Empty;
                bool muted;
                volume.GetMute(out muted);
                if(level.HasValue) {
                    volume.SetMasterVolumeLevelScalar(Math.Min(100,Math.Max(0,level.Value))/100f, ref context);
                    if(muted && level.Value>0) volume.SetMute(false,ref context);
                } else if(toggle) volume.SetMute(!muted,ref context);
                if(level.HasValue || toggle) volume.GetMute(out muted);
                volume.GetMasterVolumeLevelScalar(out amount);
                Muted=muted; Level=(int)Math.Round(amount*100); Ready=true;
            } catch(COMException) { Ready=false;Level=0;Muted=false; }
              catch(InvalidCastException) { Ready=false;Level=0;Muted=false; }
            finally {
                if(endpoint!=null) Marshal.ReleaseComObject(endpoint);
                if(device!=null) Marshal.ReleaseComObject(device);
                if(devices!=null) Marshal.ReleaseComObject(devices);
            }
        }
    }
}
