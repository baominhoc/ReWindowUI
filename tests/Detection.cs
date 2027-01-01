using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        static void DetectionStatus()
        {
            var front=Windows.ActiveApp(true,true);
            Console.WriteLine("T3 desktop detected="+(Windows.FindT3()!=null)+" AI app="+(front.App??"none")+
                " game detected="+(front.Game!=null));
            IslandSignal run;
            bool read=T3Activity.TryRead(T3Activity.FileName,0,out run);
            Console.WriteLine("T3 local status readable="+read+" state="+(run==null?"none":run.State)+
                " label="+(run==null?"none":run.Label)+" time="+(run!=null && run.StartedUtc>0));
            var probe=new ActivityProbe();
            var watch=Stopwatch.StartNew();
            IslandSignal ai=null,game=null;
            for(int i=0;i<12;i++) probe.Read(true,true,out ai,out game);
            Console.WriteLine("Desktop detector state="+(ai==null?"none":ai.State)+" game="+(game!=null)+
                " average="+(watch.Elapsed.TotalMilliseconds/12).ToString("F2")+"ms");
            var dock=new Dock();
            try {
                dock.area=new Rect(-15000,-15000,1600,900);
                dock.BuildBar();
                dock.Dispatcher.BeginInvoke(new Action(dock.ConfigureDetection));
                WaitForAnimation(()=>dock.probe!=null && !dock.sampling,6000);
                Console.WriteLine("WPF automatic status="+dock.island.Item.Kind+
                    " state="+(dock.activity.Ai==null?"none":dock.activity.Ai.State));
            } finally { dock.Close(); }
        }

        [DllImport("winsqlite3.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int sqlite3_open16(string path,out IntPtr db);
        [DllImport("winsqlite3.dll")]
        static extern int sqlite3_exec(IntPtr db,string sql,IntPtr callback,IntPtr arg,IntPtr error);
        [DllImport("winsqlite3.dll")]
        static extern int sqlite3_close(IntPtr db);

        static void T3Fixture()
        {
            string path=Path.Combine(Path.GetTempPath(),"ReWindow-"+Guid.NewGuid().ToString("N")+".sqlite");
            IntPtr db=IntPtr.Zero;
            try {
                IslandSignal item;
                Require(!T3Activity.TryRead(path,0,out item) && !File.Exists(path),"Created a missing T3 database");
                Require(sqlite3_open16(path,out db)==0,"Unable to create status fixture");
                Action<string> sql=s=>Require(sqlite3_exec(db,s,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)==0,"Status fixture SQL error");
                Require(!T3Activity.TryRead(path,0,out item),"Missing schema reported a valid state");
                sql(@"CREATE TABLE orchestration_v2_projection_threads(thread_id,deleted_at,archived_at);
                      CREATE TABLE orchestration_v2_projection_runs(thread_id,status,provider,requested_at,completed_at);
                      CREATE TABLE orchestration_v2_projection_runtime_requests(thread_id,status,created_at,resolved_at);
                      INSERT INTO orchestration_v2_projection_threads VALUES(1,NULL,NULL),(2,NULL,NULL),(3,NULL,'x');
                      INSERT INTO orchestration_v2_projection_runs VALUES
                        (1,'completed','codex','2027-01-01T00:01:00Z','x'),
                        (3,'running','codex','2027-01-02T00:01:00Z',NULL);");
                Require(T3Activity.TryRead(path,0,out item) && item==null,"Replayed archived or finished job");
                sql(@"INSERT INTO orchestration_v2_projection_runs VALUES(1,'running','codex','2027-01-01T00:02:00Z',NULL);
                      INSERT INTO orchestration_v2_projection_runtime_requests VALUES(1,'pending','2027-01-01T00:01:00Z',NULL);");
                Require(T3Activity.TryRead(path,0,out item) && item.State=="start" && item.Label.Contains("Codex") &&
                    item.StartedUtc>0,"Wrong provider, time or stale request");
                long first=item.SourceId;
                sql(@"INSERT INTO orchestration_v2_projection_runs VALUES(2,'running','claude','2027-01-01T00:04:00Z',NULL);
                      INSERT INTO orchestration_v2_projection_runtime_requests VALUES(1,'pending','2027-01-01T00:03:00Z',NULL);");
                Require(T3Activity.TryRead(path,first,out item) && item.State=="review" && item.SourceId==first &&
                    item.Label.Contains("2 tasks"),"Input request did not take precedence");
                sql(@"UPDATE orchestration_v2_projection_runtime_requests SET status='resolved';
                      UPDATE orchestration_v2_projection_runs SET status='interrupted' WHERE thread_id=2;");
                Require(T3Activity.TryRead(path,first,out item) && item.State=="start","Review did not resume");
                foreach(string status in new[]{"completed","failed","interrupted"}) {
                    sql("UPDATE orchestration_v2_projection_runs SET status='"+status+"',completed_at='x' WHERE rowid="+first);
                    Require(T3Activity.TryRead(path,first,out item) &&
                        (status=="interrupted"?item==null:item.State==(status=="completed"?"done":"failed")),"Invalid end state");
                    Require(T3Activity.TryRead(path,0,out item) && item==null,"Replayed a prior status at startup");
                }
                sql("BEGIN EXCLUSIVE");
                Require(!T3Activity.TryRead(path,first,out item),"Locked DB should retry");
                sql("ROLLBACK");
                Console.WriteLine("T3 read-only fixture, concurrent jobs, input, completion, cancellation and contention passed");
            } finally {
                if(db!=IntPtr.Zero) sqlite3_close(db);
                if(File.Exists(path)) File.Delete(path);
            }
        }

        static void DetectionChecks()
        {
            T3Fixture();
            Require(AppRecognition.Game("RobloxPlayerBeta","","")=="Roblox","Roblox missing");
            Require(AppRecognition.Game("VALORANT-Win64-Shipping","","")=="VALORANT","Valorant missing");
            Require(AppRecognition.Game("javaw","","Minecraft 1.21")=="Minecraft" &&
                AppRecognition.Game("javaw","","My IDE")==null,"Java confused with Minecraft");
            Require(AppRecognition.Game("xyz",@"D:\SteamLibrary\steamapps\common\Example\game.exe","")=="Example" &&
                AppRecognition.Game("app",@"C:\XboxGames\Example\content\app.exe","")=="Example","Missing library game");
            foreach(var app in new[]{"Steam","RobloxStudioBeta","RobloxCrashHandler","Discord","foo","chrome","explorer"})
                Require(AppRecognition.Game(app,"","Roblox")==null,"Incorrect game match for "+app);
            Require(AppRecognition.Game("tool",@"D:\steamapps\common\Wallpaper Engine\tool.exe","")==null &&
                AppRecognition.Game("EpicGamesLauncher",@"C:\Epic Games\Launcher\EpicGamesLauncher.exe","")==null,"Launcher or utility matched");
            Require(AppRecognition.AiApp("chrome","New chat - ChatGPT - Google Chrome")=="ChatGPT" &&
                AppRecognition.AiApp("chrome","How to use ChatGPT - YouTube - Google Chrome")==null &&
                AppRecognition.AiApp("Claude","")=="Claude","AI app recognition");
            var clock=TimeSpan.Zero;
            var state=new IslandActivity(()=>clock);
            var timer=new FocusTimer(()=>clock);
            var sample=new ActivityProbe();
            var roblox=new ActiveWindow {Game="Roblox",Pid=42};
            var desktop=new ActiveWindow();
            bool flash=false;
            var kind=ActivityKind.Game;
            Require(state.Detect(kind,sample.ObserveGame(roblox,false),ref flash) && flash,"No game start");
            flash=false;
            clock+=TimeSpan.FromSeconds(10);
            Require(!state.Detect(kind,sample.ObserveGame(roblox,true),ref flash) && !flash,"Repeated notification");
            state.Detect(kind,sample.ObserveGame(desktop,true),ref flash);
            Require(state.Game.State=="away" && state.Current(timer,DateTime.Now).Kind==ActivityKind.Clock,"Alt-Tab retained priority");
            state.Detect(kind,sample.ObserveGame(new ActiveWindow{Own=true},true),ref flash);
            Require(state.Game.State=="away","Dock took foreground");
            state.Detect(kind,sample.ObserveGame(roblox,true),ref flash);
            Require(!flash && state.Game.Describe(clock).Detail.Contains("10s"),"Re-enter reset time");
            for(int i=0;i<3;i++) {
                state.Detect(kind,sample.ObserveGame(desktop,false),ref flash);
                Require(flash==(i==2),"Game disappearance debounce failed");
            }
            Require(state.Game.Finished && sample.ObserveGame(desktop,false)==null,"Game stayed active");
            state.Clear(kind);
            state.Detect(kind,sample.ObserveGame(roblox,true),ref flash);
            Require(state.Game!=null,"Dismissed history suppressed a new session");
            state.Clear(kind);
            state.Clear(kind);
            state.Detect(kind,sample.ObserveGame(roblox,true),ref flash);
            Require(state.Game==null,"Dismissed game immediately returned");
            var next=new ActiveWindow {Game="Roblox",Pid=43};
            state.Detect(kind,sample.ObserveGame(next,true),ref flash);
            Require(state.Game.SourceId==43,"Suppressed new game");
            state.Receive(IslandSignal.Parse("game start Manual"));
            state.Detect(kind,sample.ObserveGame(roblox,true),ref flash);
            Require(state.Game.Label=="Manual","Automatic game replaced script");
            kind=ActivityKind.Ai;
            var claude=new ActiveWindow { Pid=15,App="Claude" };
            var badge=sample.ObserveAi(claude,false,null);
            Require(!badge.Describe(clock).Busy && badge.State=="app","Focused app reported as working");
            var job=new IslandSignal {Kind=kind,SourceId=91,Label="T3 Code",State="start"};
            state.Detect(kind,sample.ObserveAi(claude,false,job),ref flash);
            Require(sample.ObserveAi(desktop,true,null)==job,"Dropped AI during transient lock");
            Require(sample.ObserveAi(desktop,false,null)==null,"Interrupted task reported as completed");
            state.Clear(kind);
            Require(!state.Detect(kind,job,ref flash),"Dismissed job returned");
            Console.WriteLine("Recognition, Alt-Tab, session timers, dismissal and manual signal precedence passed");
            DetectionUiChecks();
        }

        static void DetectionUiChecks()
        {
            var original=Profile.Serialize();
            Profile.Parse(new string[0]);
            var dock=new Dock(delegate {},new FakePlayback {Ready=true,Level=31},delegate {});
            dock.area=new Rect(-15000,-15000,1280,720);
            dock.PopulateFixture(2,2);
            dock.BuildBar();
            try {
                var game=new IslandSignal {SourceId=1,State="start",Kind=ActivityKind.Game,Label="Roblox"};
                var ai=new IslandSignal {SourceId=9,State="review",Kind=ActivityKind.Ai,Label="T3 Code"};
                game.Target=new ActiveWindow {Game=game.Label,Pid=1};
                ai.Target=new ActiveWindow {App=ai.Label,Pid=9};
                dock.ApplyDetection(ai,game);
                Require(dock.island.Item.Title=="AI needs input","Urgent signal lost");
                dock.TestPanel("home");
                Require(Named<Button>(dock.flyout.Body,"Switch to T3 Code").IsEnabled &&
                        Named<Button>(dock.flyout.Body,"Switch to Roblox").IsEnabled,"Missing switch actions");
                Click(Named<Button>(dock.flyout.Body,"Dismiss AI"));
                dock.ApplyDetection(ai,game);
                Require(dock.activity.Ai==null && dock.activity.Game==game,"Unexpected return after dismiss");
                dock.TestPanel("quick");
                Click(Named<Button>(dock.flyout.Body,"Detect games"));
                Require(!Profile.DetectGames && dock.activity.Game==null && Profile.DetectAi,"Game detection toggle failed");
                Click(Named<Button>(dock.flyout.Body,"Detect AI activity"));
                Profile.Parse(Profile.Serialize());
                Require(!Profile.DetectAi && !Profile.DetectGames,"Disabled detectors not persisted");
                dock.ApplyDetection(ai,game);
                Require(dock.activity.Game==null && dock.activity.Ai==null,"Disabled status leaked");
                Console.WriteLine("Panel priority, dismiss and independent detection settings passed");
            } finally {dock.Close();Profile.Parse(original);}
        }
    }
}
