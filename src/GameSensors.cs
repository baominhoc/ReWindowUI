using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace ReWindow
{
    internal sealed class GameSample
    {
        public int? Fps,CpuTemp,GpuTemp,GpuUsage,CpuUsage,RamUsage,PingMs;
        public double? FrameMs,UsedRam,TotalRam,UsedVram,TotalVram;
        public bool Afterburner,Rtss,CoreTemp,FromPresentMon;
        public string GpuName;
        public int? VramUsage {
            get {return TotalVram>0 && UsedVram.HasValue?
                (int?)Math.Min(100,Math.Round(UsedVram.Value*100/TotalVram.Value)):null;}
        }
    }

    internal sealed class GameSensors : IDisposable
    {
        readonly Windows.Usage usage=new Windows.Usage();
        readonly NvidiaStats gpu=new NvidiaStats();
        internal const string PingTarget="8.8.8.8";
        Task<int?> pendingPing;
        int pingPid;
        static async Task<int?> MeasurePing()
        {
            try {
                using(var probe=new Ping()) {
                    var reply=await probe.SendPingAsync(IPAddress.Parse(PingTarget),800).ConfigureAwait(false);
                    if(reply.Status==IPStatus.Success) return (int)reply.RoundtripTime;
                }
            } catch(PingException) {}
              catch(System.Net.Sockets.SocketException) {}
              catch(InvalidOperationException) {}
              catch(PlatformNotSupportedException) {}
            return null;
        }
        internal GameSample Sample(int pid,bool measurePing=false)
        {
            var sample=new GameSample();
            // Read the preceding tick's result without holding up frame or
            // temperature updates. An unreachable target never becomes 0 ms.
            if(!measurePing || pid!=pingPid) pendingPing=null;
            if(measurePing && (pendingPing==null || pendingPing.IsCompleted)) {
                if(pendingPing!=null && pendingPing.Status==TaskStatus.RanToCompletion)
                    sample.PingMs=pendingPing.Result;
                pingPid=pid;
                pendingPing=MeasurePing();
            }
            usage.Read(sample);
            gpu.Read(sample);
            GameSensorMaps.Read(sample,pid);
            return sample;
        }
        public void Dispose() {gpu.Dispose();}
    }

    // Read the public monitoring buffers from the MSI Afterburner and RTSS
    // SDKs. Reopen read-only views so restarted providers cannot leave stale data.
    internal static class GameSensorMaps
    {
        const uint Mahm=0x4D41484D,Rtss=0x52545353;
        static void ReadMap(string name,Action<MemoryMappedViewAccessor> read)
        {
            try {
                using(var file=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read))
                using(var view=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)) read(view);
            } catch(FileNotFoundException) {}
              catch(IOException) {}
              catch(UnauthorizedAccessException) {}
              catch(ArgumentException) {}
        }

        public static void Read(GameSample sample,int pid)
        {
            ReadMap("MAHMSharedMemory",v=>ReadMsi(v,sample,DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            ReadMap("RTSSSharedMemoryV2",v=>ReadFrames(v,sample,pid,unchecked((uint)Environment.TickCount)));
        }

        static bool Header(MemoryMappedViewAccessor view,uint signature)
        {
            return view.Capacity>=32 && view.ReadUInt32(0)==signature && (view.ReadUInt32(4)>>16)==2;
        }
        static bool Fits(long capacity,long offset,long stride,long count,int minimum)
        {
            return offset>=20 && offset<=capacity && stride>=minimum && count<=4096 && count<=(capacity-offset)/stride;
        }

        internal static void ReadFrames(MemoryMappedViewAccessor v,GameSample s,int pid,uint now)
        {
            if(!Header(v,Rtss)) return;
            long step=v.ReadUInt32(8),table=v.ReadUInt32(12),count=v.ReadUInt32(16);
            if(!Fits(v.Capacity,table,step,count,284)) return;
            s.Rtss=true;
            if(pid<=0) return;
            for(long i=0;i<count;i++) {
                long entry=table+i*step;
                if(v.ReadInt32(entry)!=pid) continue;
                // Instantaneous RTSS measurement, filtered to the foreground
                // game. Millisecond ticks wrap approximately every 49.7 days.
                uint end=v.ReadUInt32(entry+272),start=v.ReadUInt32(entry+268),frames=v.ReadUInt32(entry+276);
                uint interval=unchecked(end-start);
                if(start==0 || interval==0 || interval>10000 || frames==0 ||
                   unchecked((int)(now-end))>4000 || unchecked((int)(now-end))< -250 ||
                   v.ReadInt32(entry)!=pid || v.ReadUInt32(entry+272)!=end) continue;
                double fps=1000.0*frames/interval;
                if(fps>10000) continue;
                s.Fps=(int)Math.Round(fps);
                s.FrameMs=interval/(double)frames;
                return;
            }
        }

        internal static void ReadMsi(MemoryMappedViewAccessor v,GameSample s,long now)
        {
            if(!Header(v,Mahm)) return;
            long table=v.ReadUInt32(8),count=v.ReadUInt32(12),step=v.ReadUInt32(16);
            if(!Fits(v.Capacity,table,step,count,1324)) return;
            long age=now-v.ReadUInt32(20);
            if(age< -2 || age>10) return;
            s.Afterburner=true;
            int? hottest=null;
            for(long i=0;i<count;i++) {
                long entry=table+i*step;
                // MAHM v2: five MAX_PATH strings, data, min, max, flags, GPU, source ID.
                uint source=v.ReadUInt32(entry+1320);
                float value=v.ReadSingle(entry+1300);
                if(!(value>=0 && value<1000000)) continue;
                int n=(int)Math.Round(value);
                if(source==0x80 && value>0 && value<160) {
                    var bytes=new byte[64];
                    v.ReadArray(entry,bytes,0,bytes.Length);
                    string label=Encoding.ASCII.GetString(bytes).Split('\0')[0];
                    if(label.Equals("CPU temperature",StringComparison.OrdinalIgnoreCase) ||
                       label.Equals("CPU package",StringComparison.OrdinalIgnoreCase)) s.CpuTemp=n;
                    else if(!hottest.HasValue || n>hottest.Value) hottest=n;
                }
                if(source==0x00 && !s.GpuTemp.HasValue && value>0 && value<160) s.GpuTemp=n;
                if(source==0x30 && !s.GpuUsage.HasValue && value<=100) s.GpuUsage=n;
                if(source==0x31 && !s.UsedVram.HasValue) s.UsedVram=value/1024.0;
            }
            if(!s.CpuTemp.HasValue && hottest.HasValue) {s.CpuTemp=hottest;s.CoreTemp=true;}
        }
    }

    // Use the installed NVIDIA driver directly. No nvidia-smi process per tick.
    internal sealed class NvidiaStats : IDisposable
    {
        const string Lib="nvml.dll";
        [StructLayout(LayoutKind.Sequential)] struct Utilization {public uint Gpu,Memory;}
        [StructLayout(LayoutKind.Sequential)] struct MemoryInfo {public ulong Total,Free,Used;}
        [StructLayout(LayoutKind.Sequential)] struct MemoryInfoV2 {public uint Version;public ulong Total,Reserved,Free,Used;}
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlInit_v2();
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlShutdown();
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr handle);
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetName(IntPtr handle,StringBuilder name,uint size);
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetUtilizationRates(IntPtr handle,out Utilization usage);
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetTemperature(IntPtr handle,uint sensor,out uint degrees);
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetMemoryInfo(IntPtr handle,out MemoryInfo stats);
        [DllImport(Lib)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int nvmlDeviceGetMemoryInfo_v2(IntPtr handle,ref MemoryInfoV2 stats);

        bool initialized,unavailable,oldMemoryApi;
        IntPtr device;
        string label;
        bool ReadVram(GameSample s)
        {
            if(oldMemoryApi) return false;
            var m=new MemoryInfoV2 {Version=(uint)Marshal.SizeOf(typeof(MemoryInfoV2)) | (2U<<24)};
            try {
                if(nvmlDeviceGetMemoryInfo_v2(device,ref m)!=0 || m.Total==0 || m.Used>m.Total || m.Reserved>m.Used)
                    return false;
            } catch(EntryPointNotFoundException) {oldMemoryApi=true;return false;}
            s.TotalVram=m.Total/1073741824.0;
            // WDDM drivers can report Reserved separately. Only subtract it
            // on drivers that also included the reservation in Used.
            s.UsedVram=(m.Used+m.Free==m.Total?m.Used-m.Reserved:m.Used)/1073741824.0;
            return true;
        }
        public void Read(GameSample s)
        {
            if(unavailable) return;
            try {
                if(!initialized) {
                    if(nvmlInit_v2()!=0) {unavailable=true;return;}
                    initialized=true;
                }
                if(device==IntPtr.Zero) {
                    if(nvmlDeviceGetHandleByIndex_v2(0,out device)!=0) {device=IntPtr.Zero;return;}
                    var name=new StringBuilder(128);
                    if(nvmlDeviceGetName(device,name,128)==0) label=name.ToString();
                }
                s.GpuName=label;
                Utilization usage;
                if(nvmlDeviceGetUtilizationRates(device,out usage)==0 && usage.Gpu<=100) s.GpuUsage=(int)usage.Gpu;
                uint temperature;
                if(nvmlDeviceGetTemperature(device,0,out temperature)==0 && temperature>0 && temperature<160)
                    s.GpuTemp=(int)temperature;
                MemoryInfo memory;
                if(!ReadVram(s) && nvmlDeviceGetMemoryInfo(device,out memory)==0 && memory.Total>0 && memory.Used<=memory.Total) {
                    s.TotalVram=memory.Total/1073741824.0;
                    s.UsedVram=memory.Used/1073741824.0;
                }
                if(!s.GpuTemp.HasValue && !s.GpuUsage.HasValue && !s.TotalVram.HasValue) device=IntPtr.Zero;
            } catch(DllNotFoundException) {unavailable=true;}
              catch(EntryPointNotFoundException) {unavailable=true;}
              catch(BadImageFormatException) {unavailable=true;}
        }
        public void Dispose()
        {
            if(initialized) {
                try {nvmlShutdown();} catch(EntryPointNotFoundException) {}
                initialized=false;
                device=IntPtr.Zero;
            }
        }
    }
}
