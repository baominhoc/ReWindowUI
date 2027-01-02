using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;

namespace ReWindow
{
    // Frame intervals from the Intel PresentMon console included with RTSS.
    // Average around one second of presents on the busiest swap chain. Do
    // not add frames from a menu/secondary surface to the main game's FPS.
    internal sealed class PresentIntervals
    {
        sealed class Chain
        {
            internal readonly Queue<double> Frames=new Queue<double>();
            internal double Sum;
            internal int Updated;
        }
        readonly Dictionary<string,Chain> chains=new Dictionary<string,Chain>();
        readonly int pid;
        public PresentIntervals(int pid) {this.pid=pid;}

        public void Record(string row,int now)
        {
            // --v1_metrics --no_track_input --no_track_gpu --no_track_display
            var parts=row.Split(',');
            int process;
            double ms;
            if(parts.Length<10 || !Int32.TryParse(parts[1],out process) || process!=pid ||
               !Double.TryParse(parts[9],NumberStyles.Float,CultureInfo.InvariantCulture,out ms) ||
               !(ms>=0.1 && ms<=3000)) return;
            lock(chains) {
                Chain chain;
                if(!chains.TryGetValue(parts[2],out chain)) {
                    if(chains.Count>=16) chains.Clear();
                    chains[parts[2]]=chain=new Chain();
                }
                if(unchecked((uint)(now-chain.Updated))>3000) {chain.Frames.Clear();chain.Sum=0;}
                chain.Updated=now;
                chain.Frames.Enqueue(ms);
                chain.Sum+=ms;
                while(chain.Frames.Count>1 && (chain.Sum-chain.Frames.Peek()>=1000 || chain.Frames.Count>2048))
                    chain.Sum-=chain.Frames.Dequeue();
            }
        }
        public bool Fill(GameSample sample,int now)
        {
            if(sample.Fps.HasValue) return false;
            lock(chains) {
                Chain best=null;
                foreach(var item in chains.Values) {
                    if(unchecked((uint)(now-item.Updated))>2500 || item.Sum<250) continue;
                    if(best==null || item.Frames.Count>best.Frames.Count) best=item;
                }
                if(best==null) return false;
                sample.FrameMs=best.Sum/best.Frames.Count;
                sample.Fps=(int)Math.Round(1000/sample.FrameMs.Value);
                sample.FromPresentMon=true;
                return true;
            }
        }
    }

    internal sealed class PresentMon : IDisposable
    {
        internal static readonly string Exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            @"RivaTuner Statistics Server\Plugins\Client\PresentMonDataProvider\PresentMon-2.3.1-x64.exe");
        internal readonly int Pid;
        internal readonly PresentIntervals Intervals;
        internal volatile string Status="Waiting for Windows";
        volatile bool stopped;
        NamedPipeServerStream pipe;
        internal PresentMon(int pid)
        {
            Pid=pid;
            Intervals=new PresentIntervals(pid);
        }

        // Output goes to an in-memory pipe only. This does not produce a CSV
        // on disk or require an elevated ReWindow process.
        internal static string Arguments(int pid,string stream)
        {
            // Reopening the dock mid-game replaces only our previous trace
            // for this PID. Its output pipe belonged to the old HUD.
            return "--process_id "+pid.ToString(CultureInfo.InvariantCulture)+
                " --session_name ReWindowFPS-"+pid.ToString(CultureInfo.InvariantCulture)+
                " --stop_existing_session"+
                @" --output_file \\.\pipe\"+stream+
                " --no_track_input --no_track_gpu --no_track_display --no_console_stats"+
                " --v1_metrics --terminate_on_proc_exit --timed 21600 --terminate_after_timed";
        }

        internal async Task Run()
        {
            string name="ReWindowFrames-"+Guid.NewGuid().ToString("N")+".csv";
            try {
                using(var channel=new NamedPipeServerStream(name,PipeDirection.In,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,65536,65536)) {
                    pipe=channel;
                    if(stopped) return;
                    var start=new ProcessStartInfo(Exe,Arguments(Pid,name)) {
                        WorkingDirectory=Path.GetDirectoryName(Exe),Verb="runas",UseShellExecute=true,
                        WindowStyle=ProcessWindowStyle.Hidden
                    };
                    using(var app=Process.Start(start)) {
                        if(app==null) {Status="Start failed";return;}
                        app.Exited+=delegate {channel.Dispose();};
                        app.EnableRaisingEvents=true;
                        Status="Waiting for frames";
                        await channel.WaitForConnectionAsync().ConfigureAwait(false);
                        using(var reader=new StreamReader(channel,Encoding.UTF8,true,16384)) {
                            while(!stopped) {
                                var line=await reader.ReadLineAsync().ConfigureAwait(false);
                                if(line==null) break;
                                Intervals.Record(line,Environment.TickCount);
                            }
                        }
                    }
                }
                Status="Stopped";
            } catch(Win32Exception e) {Status=e.NativeErrorCode==1223?"Cancelled":"Start failed";}
              catch(Exception) {Status="Unavailable";}
        }

        public void Dispose()
        {
            stopped=true;
            var channel=pipe;
            if(channel!=null) channel.Dispose();
        }
    }
}
