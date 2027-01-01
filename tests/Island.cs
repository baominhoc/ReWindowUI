using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        static MediaInfo SampleTrack()
        {
            return new MediaInfo { Title="Under the Aurora",Artist="Night Transit",Playing=true,
                CanToggle=true,CanPrevious=true,CanNext=true,Duration=TimeSpan.FromSeconds(247),
                Position=TimeSpan.FromSeconds(83),Updated=DateTimeOffset.UtcNow };
        }

        static void LiveSession()
        {
            bool received=false;
            MediaInfo state=null;
            using(var watcher=new MediaSession(Dispatcher.CurrentDispatcher,item=>{state=item;received=true;})) {
                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(watcher.Start));
                WaitForAnimation(()=>received,8500);
                Console.WriteLine(state==null?"No active media session":"Session metadata received. Playing="+state.Playing+
                    " • transport="+state.CanToggle+" • timeline="+(state.Duration>TimeSpan.Zero));
                Console.WriteLine("Microphone mute state available: "+Sound.DefaultMicMuted().HasValue);
            }
        }

        static void ActivityChecks()
        {
            var elapsed=TimeSpan.Zero;
            var state=new IslandActivity(()=>elapsed);
            var timer=new FocusTimer(()=>elapsed);
            var date=new DateTime(2027,1,2,14,27,0);
            Func<IslandItem> current=()=>state.Current(timer,date);
            Require(current().Kind==ActivityKind.Clock && current().Title=="14:27","Missing idle time");
            state.SetMedia(SampleTrack());
            Require(current().Kind==ActivityKind.Media,"Playing session not displayed");
            timer.Toggle();
            Require(current().Kind==ActivityKind.Focus,"Focus did not take precedence");
            state.Volume(38,false,"\uE994");
            Require(current().Kind==ActivityKind.Volume && current().Progress==.38,"Volume missing");
            elapsed+=TimeSpan.FromSeconds(3);state.Expire();timer.Advance();
            Require(current().Title=="24:57","Timer didn't advance behind the notice");
            timer.Toggle();Require(current().Detail=="Paused","Pause missing");
            state.Receive(IslandSignal.Parse("ai review Confirm the next step"));
            elapsed+=TimeSpan.FromSeconds(10);state.Expire();
            Require(current().Title=="AI needs input","Review disappeared");
            state.Receive(IslandSignal.Parse("ai clear"));
            timer.Reset(15);
            state.Receive(IslandSignal.Parse("build start Example"));
            Require(current().Kind==ActivityKind.Build,"Build start missing");
            elapsed+=TimeSpan.FromSeconds(12);
            state.Receive(IslandSignal.Parse("build done"));
            Require(current().Detail=="12s  ·  Example","Build duration or label lost");
            elapsed+=TimeSpan.FromSeconds(10);state.Expire();
            Require(current().Kind==ActivityKind.Media,"Music not resumed");
            state.SetMedia(null);
            state.Receive(IslandSignal.Parse("game start Session"));
            Require(current().Kind==ActivityKind.Game,"Game session not displayed");
            state.Receive(IslandSignal.Parse("game clear"));
            Require(!state.Microphone(false) && state.Microphone(true) && current().Kind==ActivityKind.Mic,"Mic transition missing");
            Require(!state.Microphone(null),"Missing device generated a notification");
            elapsed+=TimeSpan.FromMinutes(4);state.Expire();
            Require(current().Kind==ActivityKind.Clock && state.Build==null,"Stale status after expiry");
            Require(IslandSignal.Parse("ai open random")==null && IslandSignal.Parse("build review")==null &&
                IslandSignal.Parse("test start")==null && IslandSignal.Parse("ai start "+new string('x',365))==null,"Invalid signal accepted");
            Require(IslandSignal.Parse("ai start First\nline").Label=="First line","Multiline input leaked");
            var track=SampleTrack();
            Require(track.At(track.Updated.AddHours(1))==track.Duration,"Media timeline exceeded duration");
            Require(ElapsedText(TimeSpan.FromHours(25))=="25:00:00","Long timeline wrapped");
            Console.WriteLine("Island priority, elapsed time, notice expiry and input validation passed");
        }

        static void IslandChecks()
        {
            ActivityChecks();
            var state=Profile.Serialize();
            bool motion=UI.Motion;
            UI.Motion=false;Profile.Parse(new string[]{"top"});
            var dock=new Dock(delegate{},new FakePlayback{Ready=true,Level=52},delegate{});
            dock.area=new Rect(-15000,-15000,1920,1080);
            dock.PopulateFixture(4,7);
            dock.typingHint=VietnameseOn;
            dock.BuildBar();
            try {
                double width=dock.Width;
                double initial=dock.capsule.Width;
                var media=SampleTrack();
                dock.OnMedia(media);
                Layout(dock.islands);
                Require(dock.capsule.Width>initial && dock.Width==width,"Island never expanded or changed the HWND");
                dock.AssertDockSize("media");
                Save(dock.islands,"island-music",(int)dock.Width,78);
                Save(dock.PageContent("home"),"island-home");
                dock.ReceiveActivity(IslandSignal.Parse("ai review Verify the changes"));
                Layout(dock.islands);
                Save(dock.islands,"island-review",(int)dock.Width,78);
                dock.ReceiveActivity(IslandSignal.Parse("build start ReWindow"));
                dock.ReceiveActivity(IslandSignal.Parse("build done"));
                Save(dock.PageContent("home"),"island-activity");
                Transport? clicked=null;
                dock.transportOverride=button=>clicked=button;
                dock.TestPanel("home");
                Click(Named<Button>(dock.flyout.Body,"Pause media"));
                Require(clicked==Transport.PlayPause,"Pause routed incorrectly");
                Click(Named<Button>(dock.flyout.Body,"Previous track"));
                Require(clicked==Transport.Previous,"Previous routed incorrectly");
                Click(Named<Button>(dock.flyout.Body,"Next track"));
                Require(clicked==Transport.Next,"Next routed incorrectly");
                Click(Named<Button>(dock.flyout.Body,"Dismiss AI"));
                Require(dock.activity.Ai==null && dock.activity.Build!=null,"Dismiss removed wrong source");
                dock.Dismiss();
                dock.activity.Clear(ActivityKind.Build);
                dock.Fold();
                Require(dock.folded,"Dock must be folded for notice");
                dock.ObserveVolume(true,37,false,true);
                Require(dock.folded && dock.peek!=null && dock.flyout==null && !dock.ShowActivated,"Notice opened a window");
                dock.OpenIsland();
                Require(!dock.folded && dock.peek==null && dock.page=="home","Could not expand folded activity");
                dock.OpenIsland();
                Require(dock.flyout==null,"Second click did not close Island");
                dock.TestPanel("quick");
                Click(Named<Button>(dock.flyout.Body,"Show now playing"));
                Require(!Profile.ShowMedia && dock.activity.Media==null && Profile.Serialize().Contains("hide-now-playing"),
                    "Privacy toggle failed to clear the media session");
                Click(Named<Button>(dock.flyout.Body,"Show now playing"));
                Require(Profile.ShowMedia && !Profile.Serialize().Contains("hide-now-playing"),"Media toggle not restored");
                dock.Dismiss();
                dock.activity.Clear(ActivityKind.Volume);
                dock.PresentIsland(DateTime.Now,false);
                Layout(dock.islands);
                Require(dock.capsule.Width==initial && dock.island.Item.Kind==ActivityKind.Clock,"Clock did not return");
                dock.OnMedia(media);
                foreach(int w in new[]{280,320,375,448,640,820,960,1024,1280,1920}) {
                    dock.SetWorkArea(new Rect(-15000,-15000,w,520));
                    dock.ReceiveActivity(IslandSignal.Parse("ai review "+new string('w',118)));
                    dock.AssertDockSize("island "+w);
                    dock.CheckPanelSize("home","status "+w);
                }
                Console.WriteLine("Island layouts, media controls, dismiss and folded notification passed");
            } finally {dock.Close();UI.Motion=motion;Profile.Parse(state);}
        }
        void SaveIslandDemo()
        {
            var song=SampleTrack();
            OnMedia(song);
            Save(islands,"island-sample",(int)Width,(int)Height);
            OnMedia(null);
        }
        void CheckIslandHost()
        {
            var hwnd=new System.Windows.Interop.WindowInteropHelper(this).Handle;
            Fold();
            WaitForAnimation(()=>folded);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var fg=Windows.GetForegroundWindow();
            Require(!IslandMessages.SendTo(hwnd,"bad action"),"Accepted invalid message");
            Require(IslandMessages.SendTo(hwnd,"build start test"),"No local message acknowledgement");
            WaitForAnimation(()=>activity.Build!=null && activity.Build.Label=="test" && peek!=null && barSurface.CacheMode==null);
            Require(folded && peek.IsVisible && !islands.IsVisible,"Folded notice revealed the entire dock");
            if(UI.Transparency && Environment.OSVersion.Version.Build>=19041)
                Require(IsWindowVisible(frost.Handle),"No glass behind folded notice");
            Reveal();
            WaitForAnimation(()=>barSurface.CacheMode==null && islands.IsVisible && peek==null);
            Require(IslandMessages.SendTo(hwnd,"build done test"),"Completion not acknowledged");
            WaitForAnimation(()=>activity.Build.Finished && island.Item.Title=="Build passed");
            Require(flyout==null && Windows.GetForegroundWindow()==fg,"Status stole keyboard focus");
            Require(IslandMessages.SendTo(hwnd,"build clear"),"Clear rejected");
            WaitForAnimation(()=>activity.Build==null);
            Console.WriteLine("Live message delivery and non-activation passed");
        }
    }
}
