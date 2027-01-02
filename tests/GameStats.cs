using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReWindow
{
    internal sealed partial class FrostLayer
    {
        internal float VisibleBlur {get {return root!=null && root.IsVisible?appliedSigma:0;}}
        internal float MaskRadius {
            get {
                if(sprites.Count==0) return 0;
                var clip=(global::Windows.UI.Composition.CompositionGeometricClip)sprites[0].Clip;
                return ((global::Windows.UI.Composition.CompositionRoundedRectangleGeometry)clip.Geometry).CornerRadius.X;
            }
        }
    }

    internal sealed partial class Dock
    {
        static byte[] HudPixel(FrameworkElement element,int x,int y)
        {
            element.UpdateLayout();
            var image=new RenderTargetBitmap(236,156,96,96,PixelFormats.Pbgra32);
            image.Render(element);
            var result=new byte[4];
            image.CopyPixels(new Int32Rect(x,y,1,1),result,4,0);
            return result;
        }

        static void GameGlassChecks()
        {
            if(!UI.Transparency || Environment.OSVersion.Version.Build<19041) return;
            var original=Profile.Serialize();
            bool motion=UI.Motion;
            UI.Motion=false;
            Profile.Parse(new[]{"glass-tint=2","blur-sigma=1.7"});
            var dock=new Dock(delegate {},new FakePlayback {Ready=true},delegate {});
            var hud=dock.overlay=new GameOverlay();
            var full=new Rect(-15000,-15000,236,156);
            try {
                dock.area=new Rect(-15000,-15000,1280,950);
                dock.BuildBar();
                dock.TestPanel("quick");
                hud.Display(full,64,ExampleStats(120));
                WaitForAnimation(()=>hud.Frost.Handle!=IntPtr.Zero && IsWindowVisible(hud.Frost.Handle));
                var layer=hud.Frost;
                double scale=VisualTreeHelper.GetDpi(hud).DpiScaleX;
                Require((GetWindowLong(layer.Handle,-20)&0x08080020)==0x08080020,"HUD blur captures clicks");
                Require(layer.VisibleBlur==1.7f && Math.Abs(layer.MaskRadius-(19*scale-1))<1,"HUD uses wrong startup blur or radius");
                var view=Visuals<GameReadout>(hud).Single();
                Require(Math.Abs(HudPixel(view,7,72)[3]-5)<=2 && HudPixel(view,1,1)[3]==0,"HUD tint or corners incorrect");
                var panel=dock.flyout.Body;
                Named<Slider>(panel,"Transparency").Value=20;
                var violet=HudPixel(view,7,72);
                Require(Math.Abs(violet[3]-204)<=2 && layer.VisibleBlur==1.7f,"Live transparency did not match or changed blur");
                Click(Named<Button>(panel,"Frost glass"));
                var frost=HudPixel(view,7,72);
                Require(!frost.SequenceEqual(violet) && frost[3]==violet[3],"Live style switch failed");
                var slider=Named<Slider>(panel,"Gaussian blur");
                slider.Value=0;
                Require(layer.VisibleBlur==0,"HUD ignored zero blur");
                hud.Display(Rect.Empty,64,null);
                Require(!IsWindowVisible(layer.Handle),"Orphan HUD backdrop after hiding");
                slider.Value=6;
                Click(Named<Button>(panel,"Violet glass"));
                hud.Display(new Rect(full.Left,full.Top,177,117),64,ExampleStats(127));
                WaitForAnimation(()=>IsWindowVisible(layer.Handle) && Math.Abs(layer.MaskRadius-(19*0.75*scale-1))<1);
                Require(layer.VisibleBlur==.6f && violet.SequenceEqual(HudPixel(view,7,72)),"Hidden HUD lost style or fractional blur");
                var embedded=new GameReadout(true) {Width=236,Height=156};
                Layout(embedded);
                Require(HudPixel(embedded,7,72)[3]==0,"Performance preview applied the tint twice");
                UI.Motion=true;
                hud.Display(Rect.Empty,64,null);
                hud.Display(full,64,ExampleStats(144));
                WaitForAnimation(()=>IsWindowVisible(layer.Handle) && ((RevealMotion)hud.Content).CacheMode==null);
                Console.WriteLine("HUD shared glass, 98% transparency, theme, 0/0.6/1.7 px blur, scaled corners and Alt+Tab passed");
            } finally {dock.Close();Profile.Parse(original);UI.Motion=motion;}
            Require(hud.Frost.Handle==IntPtr.Zero,"HUD blur not released");
        }
        static void SensorMapChecks()
        {
            var series=new PresentIntervals(44);
            series.Record("Game,99,0xA,DXGI,0,0,0,0,0,2.0",100);
            for(int i=0;i<100;i++) {
                series.Record("Game,44,0xA,DXGI,0,0,0,0,0,10.0",100+i);
                if(i%4==0) series.Record("Game,44,0xB,DXGI,0,0,0,0,0,40.0",100+i);
            }
            var frame=new GameSample();
            Require(series.Fill(frame,250) && frame.FromPresentMon && frame.Fps==100 && frame.FrameMs==10,
                "PresentMon mixed processes or swap chains");
            Require(!series.Fill(new GameSample(),3500) && !series.Fill(new GameSample {Fps=84},240),
                "PresentMon stale or took precedence over RTSS");
            string flags=PresentMon.Arguments(44,"example.csv");
            Require(flags.Contains("--process_id 44 ") && flags.Contains("--no_track_input") &&
                flags.Contains("--session_name ReWindowFPS-44 --stop_existing_session ") &&
                flags.Contains("--terminate_on_proc_exit") && flags.Contains(@"\\.\pipe\example.csv"),"Incorrect fallback scope");
            // Anonymous, synthetic SDK layouts. No changes to the live providers.
            using(var map=MemoryMappedFile.CreateNew(null,16384))
            using(var v=map.CreateViewAccessor()) {
                v.Write(0,0x52545353);v.Write(4,0x20014);v.Write(8,512);v.Write(12,112);v.Write(16,2);
                v.Write(112,25);v.Write(112+268,1000);v.Write(112+272,2000);v.Write(112+276,60);
                int entry=112+512;
                v.Write(entry,32);v.Write(entry+268,1000);v.Write(entry+272,1500);v.Write(entry+276,72);
                var s=new GameSample();
                GameSensorMaps.ReadFrames(v,s,32,2000);
                Require(s.Rtss && s.Fps==144 && Math.Abs(s.FrameMs.Value-1000d/144)<0.001,"Incorrect RTSS PID or frame interval");
                Func<int,uint,int?> fps=(pid,now)=>{var value=new GameSample();GameSensorMaps.ReadFrames(v,value,pid,now);return value.Fps;};
                Require(fps(25,2000)==60 && fps(100,2000)==null && fps(32,6000)==null && fps(0,2000)==null,
                    "Stale or unrelated FPS was used");
                v.Write(entry+268,unchecked(0U-500));v.Write(entry+272,500);
                Require(fps(32,510)==72,"RTSS tick counter wrap");
                v.Write(entry+268,500);
                Require(fps(32,510)==null,"Invalid sampling interval");
                v.Write(16,uint.MaxValue);
                Require(fps(25,2000)==null,"Out-of-range RTSS table");

                v.Write(0,0x4D41484D);v.Write(4,0x20000);v.Write(8,32);v.Write(12,6);v.Write(16,1324);v.Write(20,100);
                Action<int,string,int,float> sensor=(i,name,id,number)=>{
                    int offset=32+i*1324;
                    var bytes=Encoding.ASCII.GetBytes(name+"\0");
                    v.WriteArray(offset,bytes,0,bytes.Length);
                    v.Write(offset+1300,number);v.Write(offset+1320,id);
                };
                sensor(0,"CPU1 temperature",0x80,68);
                sensor(1,"CPU temperature",0x80,65);
                sensor(2,"GPU temperature",0,51);
                sensor(3,"GPU usage",0x30,81);
                sensor(4,"Framerate",0x50,400);
                sensor(5,"CPU3 temperature",0x80,float.MaxValue);
                s=new GameSample {GpuTemp=54};
                GameSensorMaps.ReadMsi(v,s,101);
                Require(s.Afterburner && s.CpuTemp==65 && !s.CoreTemp && s.GpuTemp==54 && s.GpuUsage==81 &&
                    !s.Fps.HasValue,"MAHM priority, GPU fallback or per-process FPS");
                sensor(1,"CPU temperature",0x80,float.NaN);
                s=new GameSample();GameSensorMaps.ReadMsi(v,s,100);
                Require(s.CpuTemp==68 && s.CoreTemp,"Invalid hottest core fallback");
                s=new GameSample();GameSensorMaps.ReadMsi(v,s,114);
                Require(!s.Afterburner && s.CpuTemp==null,"Stale temperature");
                v.Write(12,uint.MaxValue);
                GameSensorMaps.ReadMsi(v,s,101);
                Require(!s.Afterburner,"Invalid MAHM table accepted");
            }
            Console.WriteLine("RTSS per-game FPS, timing, wrap, stale data and Afterburner temperatures passed");
        }

        static GameSample ExampleStats(int? fps)
        {
            return new GameSample {Fps=fps,FrameMs=fps.HasValue?1000d/fps.Value:(double?)null,
                CpuUsage=38,CpuTemp=62,GpuUsage=81,GpuTemp=68,RamUsage=44,UsedRam=14.1,TotalRam=31.84,PingMs=28,
                UsedVram=4.6,TotalVram=8,GpuName="NVIDIA GeForce RTX 4060",Afterburner=true,Rtss=true};
        }
        static void GameStatsChecks()
        {
            SensorMapChecks();
            GameGlassChecks();
            var saved=Profile.Serialize();
            bool motion=UI.Motion;
            UI.Motion=false;
            Profile.Parse(new string[0]);
            var hud=new GameOverlay();
            var dock=new Dock(delegate {},new FakePlayback {Ready=true},delegate {});
            try {
                Require(Profile.GameHud && !Profile.AutoGameTools && Profile.HudCorner==1,"Unexpected launch opt-in");
                var client=new Rect(-1800,35,1280,700);
                for(int corner=0;corner<4;corner++) {
                    var box=GameOverlay.Placement(client,Rect.Empty,corner);
                    Require(client.Contains(box) && (box.Left<client.Left+50)==(corner%2==0) &&
                        (box.Top<client.Top+50)==(corner<2),"Incorrect game corner");
                    var shifted=GameOverlay.Placement(client,new Rect(box.Left,box.Top,box.Width,70),corner);
                    Require(client.Contains(shifted) && shifted!=box,"HUD did not avoid the bar");
                }
                Require(GameOverlay.Placement(new Rect(0,0,80,50),Rect.Empty,1).IsEmpty,"Tiny client not skipped");
                var foreground=Windows.GetForegroundWindow();
                var location=new Rect(-15000,-15000,GameReadout.HudWidth,GameReadout.HudHeight);
                hud.Display(location,27,ExampleStats(91));hud.UpdateLayout();
                var h=new WindowInteropHelper(hud).Handle;
                Require(!hud.ShowActivated && !hud.ShowInTaskbar && !hud.IsHitTestVisible &&
                    (GetWindowLong(h,-20)&0x080800A0)==0x080800A0 && foreground==Windows.GetForegroundWindow(),
                    "HUD accepts clicks, focus or Alt+Tab");
                hud.Display(Rect.Empty,27,null);
                Require(!IsWindowVisible(h),"HUD remained on screen after Alt+Tab");
                hud.Display(location,32,new GameSample());
                Require(!Visuals<TextBlock>(hud).Any(t=>t.Text=="91"),"Frame rate leaked to next game");
                Profile.ShowPing=true;
                var taller=GameOverlay.Placement(new Rect(-15000,-15000,1280,720),Rect.Empty,1);
                hud.Display(taller,32,ExampleStats(144));
                hud.UpdateLayout();
                Require(hud.Height==179 && Visuals<TextBlock>(hud).Any(t=>t.Text=="28 ms" && t.IsVisible) &&
                    Visuals<TextBlock>(hud).Any(t=>t.Text==GameSensors.PingTarget && t.IsVisible),"Ping or destination missing");
                hud.Display(taller,32,new GameSample());
                Require(!Visuals<TextBlock>(hud).Any(t=>t.Text=="28 ms"),"Timeout left stale ping");
                var demo=new GameReadout {Width=GameReadout.HudWidth,Height=GameReadout.HudHeight};
                foreach(int rate in new[]{130,138,136,140,137,141,134,140,119,102,111,128,140,141,139,143,136,141,139,140,138,145,144,141,128,132,142,138,146,144})
                    demo.Update(ExampleStats(rate));
                Save(demo,"game-hud");
                dock.area=new Rect(-15000,-15000,1280,900);dock.BuildBar();
                dock.gameStats=ExampleStats(144);
                dock.TestPanel("quick");
                Click(Named<Button>(dock.flyout.Body,"Performance"));
                Require(dock.page=="system","Performance panel unreachable");
                dock.TestPanel("system");
                var panel=dock.flyout.Body;
                var ping=Named<Button>(panel,"Internet ping");
                Click(ping);
                Require(!Profile.ShowPing && GameReadout.HudHeight==156,"Could not hide ping");
                Click(ping);
                Click(Named<Button>(panel,"Auto-start MSI tools"));
                Click(Named<Button>(panel,"PresentMon fallback"));
                Click(Named<Button>(panel,"Bottom left"));
                Profile.Parse(Profile.Serialize());
                Require(Profile.HudCorner==2 && Profile.AutoGameTools && Profile.UsePresentMon && Profile.ShowPing,"HUD settings lost");
                for(int i=1;i<=5;i++) Require(dock.NeedFrameSource(42,true,false)==(i==5),"PresentMon delay");
                Require(!dock.NeedFrameSource(42,true,true) && !dock.NeedFrameSource(42,false,false) &&
                    !dock.NeedFrameSource(43,true,false),"Unexpected fallback");
                var target=new IslandSignal {Kind=ActivityKind.Game,State="start",SourceId=42,Target=new ActiveWindow {Pid=42}};
                Require(!dock.ShouldStartTools(IslandSignal.Parse("game start Test"),true) &&
                    !dock.ShouldStartTools(target,false) && dock.ShouldStartTools(target,true) &&
                    !dock.ShouldStartTools(target,true),"Automatic tool start without a new foreground game");
                target.State="away";dock.ShouldStartTools(target,false);target.State="start";
                Require(!dock.ShouldStartTools(target,true),"Repeated prompts after Alt+Tab");
                dock.ShouldStartTools(null,false);
                Require(dock.ShouldStartTools(target,true),"New game did not rearm tools");
                Save(panel,"game-performance");
                Click(Named<Button>(panel,"Show in games"));
                Profile.Parse(Profile.Serialize());
                Require(!Profile.GameHud && Profile.DetectGames,"Hiding HUD disabled game recognition");
                Console.WriteLine("HUD click-through, focus, resizing, switching, launch gating and settings passed");
            } finally {hud.Close();dock.Close();Profile.Parse(saved);UI.Motion=motion;}
        }

        static void LiveSensors(bool ping)
        {
            IntPtr h=IntPtr.Zero,response;
            while((h=FindWindowEx(IntPtr.Zero,h,null,"ReWindow"))!=IntPtr.Zero) {
                if(!Windows.IsReWindow(h)) continue;
                if(QueryPresence(h,IslandMessages.HudQuery,IntPtr.Zero,IntPtr.Zero,2,1000,out response)!=IntPtr.Zero) {
                    int code=response.ToInt32();
                    Console.WriteLine("Running HUD: "+(code>=20000?"PresentMon "+(code-20000)+" FPS":code>=10000?
                        "RTSS "+(code-10000)+" FPS":code==1?"hidden":code==2?"waiting for FPS":code==3?"cancelled":
                        code==4?"unavailable":code==5?"waiting for PresentMon":"not reported"));
                }
                break;
            }
            var active=Windows.ActiveApp(false,true);
            int pid=active.Game==null?0:active.Pid;
            using(var source=new GameSensors()) {
                var t=Stopwatch.StartNew();
                source.Sample(pid,ping);
                Console.WriteLine("Sensor startup {0}ms",t.ElapsedMilliseconds);
                Thread.Sleep(1050);
                t.Restart();
                var s=source.Sample(pid,ping);
                if(ping) Console.WriteLine("Internet ping {0}: {1}",GameSensors.PingTarget,
                    s.PingMs.HasValue?s.PingMs+" ms":"timeout");
                Console.WriteLine("Read {0:F2}ms, CPU {1}% / {2} C, RAM {3}% ({4:F2}/{5:F2} GB)",
                    t.Elapsed.TotalMilliseconds,s.CpuUsage,s.CpuTemp,s.RamUsage,s.UsedRam,s.TotalRam);
                Console.WriteLine("GPU {0}: {1}% / {2} C, VRAM {3}% ({4:F2}/{5:F2} GB)",
                    s.GpuName,s.GpuUsage,s.GpuTemp,s.VramUsage,s.UsedVram,s.TotalVram);
                Console.WriteLine("Foreground game={0} FPS={1} MAHM={2} RTSS={3}",pid!=0,s.Fps,s.Afterburner,s.Rtss);
                // The second sample also queues the next asynchronous ping.
                // Let its 800 ms timeout finish before this short-lived CLI exits.
                if(ping) Thread.Sleep(950);
            }
        }
    }
}
