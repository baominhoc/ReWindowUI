using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        GameOverlay overlay;
        ActiveWindow hudTarget;
        GameSensors sensors;
        GameSample gameStats=new GameSample();
        bool readingStats;
        int sampledPid;
        PresentMon frameSource;
        int missingFrames,missingForPid;

        internal int HudStatus
        {
            get {
                if(overlay==null || !overlay.IsVisible) return 1;
                if(gameStats.Fps.HasValue) return (gameStats.FromPresentMon?20000:10000)+gameStats.Fps.Value;
                return frameSource==null?2:frameSource.Status=="Cancelled"?3:frameSource.Status=="Unavailable"?4:5;
            }
        }

        void ResetFrames()
        {
            missingForPid=missingFrames=0;
            if(frameSource!=null) {frameSource.Dispose();frameSource=null;}
        }

        internal bool NeedFrameSource(int pid,bool foreground,bool hasFps)
        {
            if(pid!=missingForPid) {missingFrames=0;missingForPid=pid;}
            if(!Profile.UsePresentMon || !Profile.DetectGames || !Profile.GameHud || pid<=0 ||
               !foreground || hasFps || startingTools || frameSource!=null || toolsMessage!=null) {
                missingFrames=0;return false;
            }
            return ++missingFrames==5;
        }

        void CheckFrames(GameSample sample,int pid)
        {
            if(!Profile.UsePresentMon || !Profile.GameHud || pid==0) return;
            if(NeedFrameSource(pid,hudTarget!=null && Windows.GetForegroundWindow()==hudTarget.Handle,sample.Fps.HasValue)
                && File.Exists(PresentMon.Exe)) {
                var stream=frameSource=new PresentMon(pid);
                Task.Run((Func<Task>)stream.Run);
            }
            if(frameSource!=null && frameSource.Pid==pid)
                frameSource.Intervals.Fill(sample,Environment.TickCount);
        }

        void StopGameStats()
        {
            ResetFrames();
            StopToolRequest();
            if(overlay!=null) {overlay.Close();overlay=null;}
            if(!readingStats && sensors!=null) {sensors.Dispose();sensors=null;}
        }

        void SetGameTarget(IslandSignal game)
        {
            if(!monitorDesktop || quitting) return;
            var next=Profile.DetectGames && game!=null && game.State=="start"?game.Target:null;
            if(game==null || game.Finished || (frameSource!=null && game.SourceId!=frameSource.Pid)) ResetFrames();
            if(next==null) missingFrames=0;
            if(game==null || game.Finished) {
                if(attemptedGame!=0) StopToolRequest();
                if(overlay!=null) {overlay.Close();overlay=null;}
            }
            hudTarget=next;
            bool foreground=next!=null && Windows.StillOpen(next) && Windows.GetForegroundWindow()==next.Handle;
            if(ShouldStartTools(game,foreground)) StartTools();
            PositionGameHud();
        }

        void PositionGameHud()
        {
            if(!monitorDesktop || quitting) return;
            var client=Profile.GameHud && Profile.DetectGames && hudTarget!=null &&
                sampledPid==hudTarget.Pid?Windows.GameBounds(hudTarget,dpi):Rect.Empty;
            if(client.IsEmpty) {
                if(overlay!=null && overlay.IsVisible) overlay.Hide();
                return;
            }
            var dock=folded && peek==null?Rect.Empty:new Rect(Left,Top,Width,Height);
            var bounds=GameOverlay.Placement(client,dock,Profile.HudCorner);
            if(overlay==null) overlay=new GameOverlay();
            overlay.Display(bounds,sampledPid,gameStats);
        }
        int HudPid()
        {
            if(!Profile.DetectGames || hudTarget==null || !Windows.StillOpen(hudTarget)) return 0;
            if(page=="system") return hudTarget.Pid;
            return Profile.GameHud && Windows.GetForegroundWindow()==hudTarget.Handle?hudTarget.Pid:0;
        }

        // Reuse the existing one-second dock tick. Sampling runs independently
        // of game detection, and only while a game or the panel is visible.
        async void PollGameStats()
        {
            if(!monitorDesktop || readingStats || quitting) return;
            int pid=HudPid();
            if(pid==0 && page!="system") {
                if(sensors!=null) {
                    var old=sensors;sensors=null;sampledPid=0;gameStats=new GameSample();
                    await Task.Run((Action)old.Dispose);
                }
                return;
            }
            readingStats=true;
            if(sensors==null) sensors=new GameSensors();
            var source=sensors;
            bool measurePing=Profile.ShowPing;
            GameSample sample;
            try {sample=await Task.Run(()=>source.Sample(pid,measurePing));}
            catch(Exception) {sample=new GameSample();}
            finally {readingStats=false;}
            if(quitting) {source.Dispose();return;}
            if(pid!=HudPid() || (pid==0 && page!="system")) return;
            CheckFrames(sample,pid);
            gameStats=sample;sampledPid=pid;
            PositionGameHud();
            if(page=="system" && refreshPage!=null) refreshPage();
        }

        FrameworkElement HudPlacement()
        {
            var options=new UniformGrid {Rows=1,Columns=4};
            string[] labels={"Top left","Top right","Bottom left","Bottom right"};
            string[] symbols={"\u2196","\u2197","\u2199","\u2198"};
            for(int i=0;i<labels.Length;i++) {
                int index=i;
                var icon=UI.Text(symbols[i],19,UI.Lilac,true);
                icon.TextAlignment=TextAlignment.Center;
                var face=UI.Box(icon,UI.Clear,13);
                var button=UI.Button(face,labels[i],delegate {
                    Profile.HudCorner=index;SaveNow();PositionGameHud();
                    if(refreshQuick!=null) refreshQuick();
                },Double.NaN,36);
                button.Margin=new Thickness(2,0,2,0);
                Action update=delegate {
                    bool selected=Profile.HudCorner==index;
                    face.Background=UI.Brush(selected?"#BFAC83F5":"#24FFFFFF");
                    icon.Foreground=UI.Brush(selected?UI.Ink:UI.Lilac);
                };
                refreshQuick+=update;
                update();
                options.Children.Add(button);
            }
            return options;
        }
        FrameworkElement Monitor()
        {
            var metrics=new GameReadout(embedded:true);
            var hardware=UI.Text("",13,UI.Ink,true);
            var capacity=UI.Text("",12,UI.Dim);
            var data=UI.Col(metrics,UI.Space(0,10),hardware,UI.Space(0,4),capacity);
            var display=ToggleRow("Show in games","\uE7FC",()=>Profile.GameHud && Profile.DetectGames,delegate {
                Profile.GameHud=!(Profile.GameHud && Profile.DetectGames);
                if(Profile.GameHud && !Profile.DetectGames) {Profile.DetectGames=true;ConfigureDetection();}
                if(!Profile.GameHud) {StopToolRequest();missingFrames=0;}
                SaveNow();PositionGameHud();
            });
            var automatic=ToggleRow("Auto-start MSI tools","\uE916",()=>Profile.AutoGameTools,delegate {
                Profile.AutoGameTools=!Profile.AutoGameTools;
                if(!Profile.AutoGameTools) StopToolRequest();
                else attemptedGame=0;
                SaveNow();
            });
            var placement=HudPlacement();
            var internet=ToggleRow("Internet ping","\uE774",()=>Profile.ShowPing,delegate {
                Profile.ShowPing=!Profile.ShowPing;
                gameStats.PingMs=null;
                metrics.Update(gameStats);
                PositionGameHud();
                SaveNow();
            });
            internet.ToolTip="Internet round trip to "+GameSensors.PingTarget;
            var fallback=ToggleRow("PresentMon fallback","\uE9D9",()=>Profile.UsePresentMon,delegate {
                Profile.UsePresentMon=!Profile.UsePresentMon;
                if(!Profile.UsePresentMon) missingFrames=0;
                else if(frameSource!=null && (frameSource.Status=="Cancelled" || frameSource.Status=="Start failed"))
                    ResetFrames();
                SaveNow();
            });
            var sources=UI.Text("",12,UI.Dim);
            sources.TextWrapping=TextWrapping.Wrap;
            var note=UI.Text("Afterburner reads CPU temperature. If RTSS has no FPS for 5 seconds, PresentMon can measure frames. Windows may ask for approval.",12,UI.Dim);
            note.TextWrapping=TextWrapping.Wrap;
            var startLabel=UI.Text("Start tools",13,UI.Lilac,true);
            startLabel.TextAlignment=TextAlignment.Center;
            var startTools=UI.Button(startLabel,"Start MSI Afterburner and RTSS",StartTools,Double.NaN,36,UI.Faint);
            var taskLabel=UI.Text("Task Manager",13,UI.Dim,true);
            taskLabel.TextAlignment=TextAlignment.Center;
            var open=UI.Button(taskLabel,"Open Task Manager",()=>Open(()=>Process.Start(Path.Combine(Environment.SystemDirectory,"Taskmgr.exe"))),
                Double.NaN,36,UI.Faint);
            var buttons=new UniformGrid {Rows=1,Columns=2};
            startTools.Margin=new Thickness(0,0,4,0);open.Margin=new Thickness(4,0,0,0);
            buttons.Children.Add(startTools);buttons.Children.Add(open);
            bool available=GameTools.Available;
            refreshPage=delegate {
                var s=gameStats;
                metrics.Update(s);
                hardware.Text=s.GpuName??(Environment.ProcessorCount+" logical processors");
                capacity.Text="RAM "+GameReadout.Capacity(s.TotalRam)+"   ·   VRAM "+GameReadout.Capacity(s.TotalVram);
                sources.Text=toolsMessage??("Afterburner "+(s.Afterburner?"on":"off")+"   ·   RTSS "+(s.Rtss?"on":"off")+
                    (s.CoreTemp?"   ·   Hottest core":""));
                if(Profile.UsePresentMon && !File.Exists(PresentMon.Exe)) sources.Text+="   ·   PresentMon not installed";
                else if(Profile.UsePresentMon && frameSource!=null)
                    sources.Text+="   ·   PresentMon "+(s.FromPresentMon?"on":frameSource.Status);
                startTools.IsEnabled=available && !startingTools && (!s.Afterburner || !s.Rtss);
                startLabel.Text=startingTools?"Starting…":s.Afterburner && s.Rtss?"Tools active":"Start tools";
                startTools.Opacity=startTools.IsEnabled?1:0.60;
            };
            refreshPage();
            var body=UI.Col(data,TitleLine("Game overlay",""),display,internet,TitleLine("Position",""),placement,
                TitleLine("Sensor sources",""),sources,UI.Space(0,6),note,automatic,fallback,UI.Space(0,7),buttons);
            return UI.Sheet(Heading("Performance"),UI.Scroll(body));
        }
    }
}
