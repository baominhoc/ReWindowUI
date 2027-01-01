using System;
using System.Globalization;
using System.Text;
using System.Diagnostics;

namespace ReWindow
{
    internal static class IslandText
    {
        internal static string Clean(string input,int limit)
        {
            if(String.IsNullOrWhiteSpace(input)) return "";
            var b=new StringBuilder();
            foreach(char c in input) {
                if(b.Length>=limit) break;
                if(char.IsControl(c) || char.IsWhiteSpace(c)) {
                    if(b.Length>0 && b[b.Length-1]!=' ') b.Append(' ');
                } else if(CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.Format) b.Append(c);
            }
            if(b.Length>0 && char.IsHighSurrogate(b[b.Length-1])) b.Length--;
            return b.ToString().Trim();
        }
    }

    internal enum ActivityKind { Clock, Focus, Complete, Volume, Mic, Typing, Media, Build, Ai, Game, Error }

    internal sealed class IslandItem
    {
        public readonly ActivityKind Kind;
        public readonly string Title,Detail,Symbol,Accent,Compact;
        public readonly double Progress;
        public readonly bool Busy;
        public IslandItem(ActivityKind kind,string title,string detail,string symbol,string accent,
                          string compact,double progress=-1,bool busy=false)
        {
            Kind=kind;Title=title;Detail=detail;Symbol=symbol;Accent=accent;
            Compact=compact;Progress=progress;Busy=busy;
        }
    }

    internal sealed class IslandSignal
    {
        public ActivityKind Kind;
        public string State,Label;
        // Zero identifies an explicit --island message. Detected AI jobs use
        // a local run number, app-only indicators use a negative process ID.
        public long SourceId,StartedUtc;
        public ActiveWindow Target;
        public TimeSpan Started,Updated;
        public bool Urgent {get {return State=="review" || State=="failed";}}
        public bool Finished {get {return State=="done" || State=="failed";}}
        public static IslandSignal Parse(string payload)
        {
            if(String.IsNullOrEmpty(payload) || payload.Length>360) return null;
            string[] parts=payload.Split(new[]{' '},3,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length<2) return null;
            string topic=parts[0].ToLowerInvariant(),state=parts[1].ToLowerInvariant();
            ActivityKind kind;
            if(topic=="ai") kind=ActivityKind.Ai;
            else if(topic=="build") kind=ActivityKind.Build;
            else if(topic=="game") kind=ActivityKind.Game;
            else return null;
            if(state!="start" && state!="clear" && state!="done" &&
               !(state=="failed" && kind!=ActivityKind.Game) &&
               !(state=="review" && kind==ActivityKind.Ai) &&
               !(state=="update" && kind==ActivityKind.Game)) return null;
            return new IslandSignal {Kind=kind,State=state,Label=parts.Length==3?IslandText.Clean(parts[2],120):""};
        }

        public IslandItem Describe(TimeSpan elapsed)
        {
            bool ai=Kind==ActivityKind.Ai,game=Kind==ActivityKind.Game;
            string title=game?"In game":ai?"AI working":"Building";
            string symbol=game?"\uE7FC":ai?"\uE945":"\uE90F";
            string color=game?"#86E4FF":ai?"#DDBAFF":"#9DBDFF";
            string compact=game?"Game":ai?"AI":"Build";
            if(State=="app") return new IslandItem(Kind,Label,"AI app",symbol,color,"AI");
            if(State=="away") title="Game open";
            if(State=="review") {title="AI needs input";symbol="\uE8BD";color="#FFCE86";compact="Review";}
            if(Finished) {
                bool ok=State=="done";
                title=game?"Game ended":ai?(ok?"AI finished":"AI failed"):(ok?"Build passed":"Build failed");
                color=ok?"#85F0CC":"#FFA0AD";symbol=ok?"\uE73E":"\uE783";compact=ok?"Done":"Failed";
            }
            var duration=(Finished?Updated:elapsed)-Started;
            string runtime=duration.TotalHours>=1?((int)duration.TotalHours)+duration.ToString(@"\:mm\:ss"):
                duration.TotalMinutes>=1?duration.ToString(@"m\:ss"):((int)duration.TotalSeconds)+"s";
            string detail=Label;
            if(duration.TotalSeconds>=1 && State!="review" && State!="update")
                detail=detail.Length>0?runtime+"  ·  "+detail:runtime;
            return new IslandItem(Kind,title,detail,symbol,color,compact,-1,State=="start" && !game);
        }
    }

    internal sealed class IslandActivity
    {
        readonly Func<TimeSpan> elapsed;
        public MediaInfo Media {get;private set;}
        public IslandSignal Build {get;private set;}
        public IslandSignal Ai {get;private set;}
        public IslandSignal Game {get;private set;}
        public IslandItem Notice {get;private set;}
        TimeSpan noticeEnd;
        IslandSignal dismissedAi,dismissedGame;
        public bool? MicMuted {get;private set;}
        public TimeSpan Now {get {return elapsed();}}

        public IslandActivity(Func<TimeSpan> elapsed=null)
        {
            this.elapsed=elapsed??(()=>TimeSpan.FromSeconds(Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency));
        }
        public void Notify(IslandItem item,double seconds)
        {
            Notice=item;noticeEnd=Now+TimeSpan.FromSeconds(seconds);
        }
        public void Volume(int level,bool muted,string icon)
        {
            Notify(new IslandItem(ActivityKind.Volume,muted?"Muted":"Volume",level+"%",icon,
                muted?"#FFB5C8":"#CDB2FF",muted?"Mute":level+"%",muted?0:level/100d),2.3);
        }
        public void Keyboard(string mode)
        {
            Notify(new IslandItem(ActivityKind.Typing,mode=="V"?"Vietnamese":"English",
                "GoTiengViet","\uE765",UI.Lilac,mode),1.8);
        }
        public bool Microphone(bool? muted)
        {
            bool changed=MicMuted.HasValue && muted.HasValue && MicMuted!=muted;
            MicMuted=muted;
            if(changed) Notify(new IslandItem(ActivityKind.Mic,muted.Value?"Mic muted":"Mic unmuted",
                "Default microphone",muted.Value?"\uEC54":"\uE720",muted.Value?"#FFA1B5":"#91EAD4",muted.Value?"Muted":"Mic"),3);
            return changed;
        }
        public void SetMedia(MediaInfo media) {Media=media;}
        public void Receive(IslandSignal item)
        {
            var old=item.Kind==ActivityKind.Build?Build:item.Kind==ActivityKind.Ai?Ai:Game;
            if(item.State=="clear") {Clear(item.Kind);return;}
            if(old!=null && old.SourceId!=0) old=null;
            item.Updated=Now;
            item.Started=old!=null && !old.Finished && item.State!="start"?old.Started:Now;
            if(old!=null && !old.Finished && item.Label.Length==0 && item.State!="start") item.Label=old.Label;
            if(item.Kind==ActivityKind.Build) Build=item;
            if(item.Kind==ActivityKind.Ai) Ai=item;
            if(item.Kind==ActivityKind.Game) Game=item;
            if(Notice!=null && Notice.Kind==item.Kind) Notice=null;
            if(item.Finished || item.State=="review" || item.State=="start")
                Notify(item.Describe(Now),item.Urgent?8:item.State=="start"?3:5);
        }
        public void Clear(ActivityKind kind)
        {
            if(kind==ActivityKind.Build) Build=null;
            if(kind==ActivityKind.Ai && Ai!=null) {dismissedAi=Ai.Finished?null:Ai;Ai=null;}
            if(kind==ActivityKind.Game && Game!=null) {dismissedGame=Game.Finished?null:Game;Game=null;}
            if(Notice!=null && Notice.Kind==kind) Notice=null;
        }
        static bool SameSource(IslandSignal a,IslandSignal b)
        {
            return a!=null && b!=null && a.SourceId==b.SourceId &&
                (a.SourceId>0 || a.Label==b.Label);
        }
        // Repeated samples must not restart a timer, rebuild the panel or
        // resurrect a dismissed card. Explicit script messages take precedence.
        public bool Detect(ActivityKind kind,IslandSignal item,ref bool flash,bool disabled=false)
        {
            bool ai=kind==ActivityKind.Ai;
            var old=ai?Ai:Game;
            var dismissed=ai?dismissedAi:dismissedGame;
            if(SameSource(dismissed,item)) return false;
            if(ai) dismissedAi=null;else dismissedGame=null;
            if(old!=null && old.SourceId==0 && (!old.Finished || item==null ||
                (Notice!=null && Notice.Kind==kind && Now<noticeEnd))) return false;
            if(item==null) {
                if(old==null || (old.Finished && !disabled)) return false;
                if(ai) Ai=null;else Game=null;
                if(Notice!=null && Notice.Kind==kind) Notice=null;
                return true;
            }
            bool same=SameSource(old,item);
            if(item.Finished && !same) return false;
            if(same && old.State==item.State && old.Label==item.Label) {
                if(!old.Finished) old.Updated=Now;
                old.Target=item.Target;
                return false;
            }
            if(old!=null && old.Finished && item.State=="app" && Notice!=null &&
                Notice.Kind==kind && Now<noticeEnd) return false;
            var now=Now;
            item.Updated=now;
            item.Started=same?old.Started:now;
            if(!same && item.StartedUtc>0) {
                long seconds=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-item.StartedUtc;
                if(seconds>0 && seconds<=604800) item.Started-=TimeSpan.FromSeconds(seconds);
            }
            if(ai) Ai=item;else Game=item;
            if(Notice!=null && Notice.Kind==kind) Notice=null;
            bool urgent=item.Finished || item.State=="review";
            if(urgent || (!same && item.State=="start" && (Notice==null || now>=noticeEnd))) {
                Notify(item.Describe(now),item.Urgent?8:urgent?5:3);
                flash=true;
            }
            return true;
        }
        bool Expired(IslandSignal item)
        {
            return item!=null && Now-item.Updated>(item.Finished?TimeSpan.FromMinutes(2):TimeSpan.FromHours(6));
        }
        public bool Expire()
        {
            if(Notice!=null && Now>=noticeEnd) Notice=null;
            bool changed=false;
            if(Expired(Build)) {Build=null;changed=true;}
            if(Expired(Ai)) {Ai=null;changed=true;}
            if(Expired(Game)) {Game=null;changed=true;}
            return changed;
        }
        public IslandItem Current(FocusTimer timer,DateTime now)
        {
            if(Notice!=null && Now<noticeEnd) return Notice;
            if(timer.Announcing) return new IslandItem(ActivityKind.Complete,"Time’s up","Focus complete","\uE73E","#8DF0C8","Done",1);
            if(Ai!=null && Ai.State=="review") return Ai.Describe(Now);
            if(timer.Running || timer.Paused)
                return new IslandItem(ActivityKind.Focus,timer.Display,timer.Paused?"Paused":"Focusing",
                    timer.Paused?"\uE769":"\uE916",UI.Lilac,timer.Display,1-timer.Remaining.TotalMinutes/timer.Minutes);
            if(Build!=null && !Build.Finished) return Build.Describe(Now);
            if(Game!=null && Game.SourceId!=0 && Game.State=="start") return Game.Describe(Now);
            if(Ai!=null && !Ai.Finished && Ai.State!="app") return Ai.Describe(Now);
            if(Game!=null && !Game.Finished && Game.State!="away") return Game.Describe(Now);
            if(Ai!=null && Ai.State=="app") return Ai.Describe(Now);
            if(Media!=null && Media.Playing)
                return new IslandItem(ActivityKind.Media,Media.Title,String.IsNullOrWhiteSpace(Media.Artist)?"Now playing":Media.Artist,
                    "\uE8D6","#DBB5FF","Music");
            var clock=now.ToString("HH:mm",CultureInfo.InvariantCulture);
            return new IslandItem(ActivityKind.Clock,clock,now.ToString("ddd, MMM d",CultureInfo.InvariantCulture),
                "\uE823",UI.Lilac,clock);
        }
    }
}
