using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace ReWindow
{
    internal enum Transport { Previous, PlayPause, Next }

    internal sealed class MediaInfo
    {
        public string Title,Artist;
        public bool Playing,CanPrevious,CanToggle,CanNext;
        public TimeSpan Position,Duration;
        public DateTimeOffset Updated;
        public double Rate=1;
        public TimeSpan At(DateTimeOffset now)
        {
            if(Duration<=TimeSpan.Zero) return TimeSpan.Zero;
            double seconds=Position.TotalSeconds;
            if(Playing && Updated!=default(DateTimeOffset) && now>Updated)
                seconds+=(now-Updated).TotalSeconds*Rate;
            if(seconds>=Duration.TotalSeconds) return Duration;
            return seconds>0?TimeSpan.FromSeconds(seconds):TimeSpan.Zero;
        }
    }

    // Windows provides the current session. Do not poll the player, open its
    // files, record audio, or persist track history.
    internal sealed class MediaSession : IDisposable
    {
        readonly Dispatcher dispatcher;
        readonly Action<MediaInfo> publish;
        Manager manager;
        Session session;
        MediaInfo last;
        bool disposed,refreshing,pending;
        int queued,lastTimeline;
        const int Status=1, Track=2, Source=4;

        public MediaSession(Dispatcher dispatcher,Action<MediaInfo> publish)
        {
            this.dispatcher=dispatcher;
            this.publish=publish;
        }

        // The system's split .winmd files do not expose the SDK's AsTask extension.
        static Task<T> Await<T>(IAsyncOperation<T> op)
        {
            var done=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            op.Completed=(request,status)=>{
                try {done.TrySetResult(request.GetResults());}
                catch(Exception ex) {done.TrySetException(ex);}
            };
            return done.Task;
        }

        public async void Start()
        {
            try {
                var value=await Await(Manager.RequestAsync());
                if(disposed || value==null) return;
                manager=value;
                manager.CurrentSessionChanged+=SourceChanged;
                Queue(Source);
            } catch(Exception) { if(!disposed) publish(null); }
        }

        void SourceChanged(Manager sender,CurrentSessionChangedEventArgs args) { Queue(Source); }
        void MetadataChanged(Session sender,MediaPropertiesChangedEventArgs args) { Queue(Track); }
        void PlaybackChanged(Session sender,PlaybackInfoChangedEventArgs args) { Queue(Status); }
        void TimelineChanged(Session sender,TimelinePropertiesChangedEventArgs args)
        {
            // Fast players can send updates every frame. Interpolate locally.
            int now=Environment.TickCount;
            if(unchecked((uint)(now-Volatile.Read(ref lastTimeline)))<750) return;
            Volatile.Write(ref lastTimeline,now);
            Queue(Status);
        }

        void Queue(int flags)
        {
            int previous;
            do {previous=queued;} while(Interlocked.CompareExchange(ref queued,previous|flags,previous)!=previous);
            if(previous!=0 || dispatcher.HasShutdownStarted) return;
            Schedule();
        }
        void Schedule() {dispatcher.BeginInvoke(new Action(Refresh),DispatcherPriority.Background);}

        void Detach()
        {
            var old=session;
            session=null;last=null;
            if(old==null) return;
            try {old.MediaPropertiesChanged-=MetadataChanged;} catch(Exception) {}
            try {old.PlaybackInfoChanged-=PlaybackChanged;} catch(Exception) {}
            try {old.TimelinePropertiesChanged-=TimelineChanged;} catch(Exception) {}
        }

        async void Refresh()
        {
            if(disposed || refreshing) return;
            refreshing=true;
            try {
                while(!disposed && queued!=0) {
                    int flags=Interlocked.Exchange(ref queued,0);
                    if((flags&Source)!=0) {
                        Detach();
                        session=manager.GetCurrentSession();
                        if(session!=null) {
                            session.MediaPropertiesChanged+=MetadataChanged;
                            session.PlaybackInfoChanged+=PlaybackChanged;
                            session.TimelinePropertiesChanged+=TimelineChanged;
                        }
                    }
                    if(session==null) {publish(null);continue;}
                    var item=new MediaInfo();
                    if(last==null || (flags&Track)!=0) {
                        var metadata=await Await(session.TryGetMediaPropertiesAsync());
                        if(disposed || (queued&(Source|Track))!=0) continue;
                        if(metadata!=null) {
                            item.Title=IslandText.Clean(metadata.Title,160);
                            item.Artist=IslandText.Clean(metadata.Artist,120);
                        }
                    } else { item.Title=last.Title;item.Artist=last.Artist; }
                    var info=session.GetPlaybackInfo();
                    if(info==null || String.IsNullOrWhiteSpace(item.Title) ||
                       info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed ||
                       info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped) {
                        last=null;publish(null);continue;
                    }
                    item.Playing=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    var controls=info.Controls;
                    item.CanPrevious=controls.IsPreviousEnabled;
                    item.CanNext=controls.IsNextEnabled;
                    item.CanToggle=controls.IsPlayPauseToggleEnabled || (item.Playing?controls.IsPauseEnabled:controls.IsPlayEnabled);
                    try {
                        var times=session.GetTimelineProperties();
                        item.Position=times.Position-times.StartTime;
                        item.Duration=times.EndTime-times.StartTime;
                        // Live streams sometimes use MaxValue for an unknown end.
                        if(times.EndTime==TimeSpan.MaxValue) item.Duration=TimeSpan.Zero;
                        item.Updated=times.LastUpdatedTime;
                        double speed=info.PlaybackRate??1;
                        if(speed>=0 && speed<=16) item.Rate=speed;
                    } catch(Exception) { item.Duration=TimeSpan.Zero; }
                    last=item;
                    publish(item);
                }
            } catch(Exception) {
                if(!disposed) {last=null;publish(null);}
            } finally {
                refreshing=false;
                if(!disposed && queued!=0) Schedule();
            }
        }

        public async void Control(Transport action,Action failed)
        {
            if(disposed || pending || session==null || last==null) return;
            pending=true;
            bool success=false;
            try {
                var playing=session;
                if(action==Transport.Previous && last.CanPrevious)
                    success=await Await(playing.TrySkipPreviousAsync());
                else if(action==Transport.Next && last.CanNext)
                    success=await Await(playing.TrySkipNextAsync());
                else if(action==Transport.PlayPause && last.CanToggle) {
                    if(playing.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled)
                        success=await Await(playing.TryTogglePlayPauseAsync());
                    else if(last.Playing) success=await Await(playing.TryPauseAsync());
                    else success=await Await(playing.TryPlayAsync());
                }
            } catch(Exception) { success=false; }
            finally {pending=false;}
            if(disposed) return;
            if(!success) failed();
            Queue(Track);
        }

        public void Dispose()
        {
            disposed=true;
            Detach();
            if(manager!=null) {
                try {manager.CurrentSessionChanged-=SourceChanged;} catch(Exception) {}
                manager=null;
            }
        }
    }
}
