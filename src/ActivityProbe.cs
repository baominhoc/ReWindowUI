using System.IO;

namespace ReWindow
{
    // Sample serially on a worker so a busy catalog never blocks the dock.
    internal sealed class ActivityProbe
    {
        ActiveWindow t3,game;
        int untilSearch,missingGame,missedReads;
        bool away;
        long running;
        IslandSignal previousAi;

        public void Read(bool detectAi,bool detectGames,out IslandSignal ai,out IslandSignal playing)
        {
            var foreground=Windows.ActiveApp(detectAi,detectGames);
            if(!detectGames) game=null;
            playing=detectGames?ObserveGame(foreground,Windows.StillOpen(game)):null;
            ai=null;
            if(!detectAi) {
                t3=null;previousAi=null;running=0;
                untilSearch=missedReads=0;
                return;
            }
            if(foreground.App=="T3 Code") t3=foreground;
            if(!Windows.StillOpen(t3)) {
                if(t3!=null || untilSearch--<=0) {
                    t3=File.Exists(T3Activity.FileName)?Windows.FindT3():null;
                    untilSearch=4;
                }
            }
            IslandSignal run=null;
            bool ok=t3!=null && T3Activity.TryRead(T3Activity.FileName,running,out run);
            if(run!=null) run.Target=t3;
            ai=ObserveAi(foreground,t3!=null && !ok,run);
        }

        internal IslandSignal ObserveAi(ActiveWindow front,bool unavailable,IslandSignal run)
        {
            if(unavailable && running!=0 && ++missedReads<5) return previousAi;
            if(!unavailable) missedReads=0;
            if(run!=null && run.Finished) {
                if(run.SourceId!=running) run=null;
                else run.Label=previousAi.Label;
            }
            running=run!=null && !run.Finished?run.SourceId:0;
            if(run==null) {
                if(front.Own && previousAi!=null && previousAi.State=="app") return previousAi;
                if(front.App!=null && (front.App!="T3 Code" || unavailable))
                    run=new IslandSignal { Kind=ActivityKind.Ai,SourceId=-front.Pid,Label=front.App,State="app",Target=front };
            }
            previousAi=run;
            return run;
        }

        internal IslandSignal ObserveGame(ActiveWindow front,bool open)
        {
            string phase="start";
            if(front.Game!=null) {
                game=front;
                away=false;
                missingGame=0;
            } else {
                if(game==null) return null;
                if(open) missingGame=0;
                else if(++missingGame>=3) phase="done";
                // ReWindow's own panel should not take the user out of the game.
                if(!front.Own) away=true;
                if(away && phase!="done") phase="away";
            }
            var item=new IslandSignal {Kind=ActivityKind.Game,State=phase,SourceId=game.Pid,Label=game.Game,
                Target=phase=="done"?null:game};
            if(phase=="done") game=null;
            return item;
        }
    }
}
