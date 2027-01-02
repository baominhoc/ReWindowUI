using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        readonly IslandActivity activity=new IslandActivity();
        MediaSession mediaSession;
        IslandView island,peek;
        GlassSurface capsule;
        Button islandButton;
        double minIsland,maxIsland,centerBias,requestedWidth;
        TimeSpan peekUntil;
        bool checkingAudio,volumeKnown,observedMuted,activityRefreshPending;
        int observedLevel,audioVersion;
        Action refreshIslandPanel;
        readonly bool monitorDesktop;
        ActivityProbe probe;
        int detectionRevision;
        bool sampling;

        void StartIsland()
        {
            ConfigurePlayer();
            PollAudioState();
            ConfigureDetection();
        }

        void ConfigureDetection()
        {
            bool flash=false;
            if(!Profile.DetectAi) activity.Detect(ActivityKind.Ai,null,ref flash,true);
            if(!Profile.DetectGames) {
                activity.Detect(ActivityKind.Game,null,ref flash,true);
                SetGameTarget(null);
            }
            PresentIsland(DateTime.Now,false);
            detectionRevision++;
            if(!monitorDesktop || (!Profile.DetectAi && !Profile.DetectGames)) probe=null;
            else if(probe==null) probe=new ActivityProbe();
            PollActivity();
        }

        async void PollActivity()
        {
            var current=probe;
            if(current==null || sampling || quitting) return;
            int version=detectionRevision;
            bool detectAi=Profile.DetectAi,detectGames=Profile.DetectGames;
            IslandSignal ai=null,game=null;
            sampling=true;
            try {
                await Task.Run(delegate {current.Read(detectAi,detectGames,out ai,out game);});
            } catch(Exception) {
                // Foreground windows can disappear between desktop queries.
                return;
            } finally {sampling=false;}
            if(quitting || version!=detectionRevision) return;
            ApplyDetection(ai,game);
        }

        void ApplyDetection(IslandSignal ai,IslandSignal game)
        {
            SetGameTarget(game);
            bool flash=false,changed=false;
            if(Profile.DetectGames) changed=activity.Detect(ActivityKind.Game,game,ref flash);
            if(Profile.DetectAi) changed|=activity.Detect(ActivityKind.Ai,ai,ref flash);
            if(!changed) return;
            RefreshIslandPanel();
            if(flash) FlashIsland();
            else PresentIsland(DateTime.Now,true);
        }

        void ConfigurePlayer()
        {
            if(!Profile.ShowMedia) {
                if(mediaSession!=null) mediaSession.Dispose();
                mediaSession=null;
                OnMedia(null);
            } else if(started && mediaSession==null && !quitting) {
                mediaSession=new MediaSession(Dispatcher,OnMedia);
                mediaSession.Start();
            }
        }

        void OnMedia(MediaInfo item)
        {
            if(quitting) return;
            var old=activity.Media;
            if(old==null && item==null) return;
            bool changed=old==null || item==null || old.Title!=item.Title || old.Artist!=item.Artist ||
                old.Playing!=item.Playing || old.CanToggle!=item.CanToggle ||
                old.CanPrevious!=item.CanPrevious || old.CanNext!=item.CanNext;
            activity.SetMedia(item);
            if(!changed) return;
            RefreshIslandPanel();
            if(item!=null && item.Playing && (old==null || !old.Playing || old.Title!=item.Title) &&
               activity.Current(focusTimer,DateTime.Now).Kind==ActivityKind.Media) FlashIsland();
            else PresentIsland(DateTime.Now,true);
        }

        void ObserveVolume(bool ready,int level,bool muted,bool explicitChange)
        {
            bool changed=ready && volumeKnown && (observedLevel!=level || observedMuted!=muted);
            if(!ready) {volumeKnown=false;return;}
            observedLevel=level;observedMuted=muted;volumeKnown=true;
            if(!changed && !explicitChange) return;
            audioVersion++;
            string icon=muted||level==0?"\uE74F":level>65?"\uE995":level>32?"\uE994":"\uE993";
            activity.Volume(level,muted,icon);
            FlashIsland();
        }

        // Check endpoint state off the dispatcher. An older background read
        // must never undo a more recent change from the slider or mouse wheel.
        void PollAudioState()
        {
            if(checkingAudio || quitting || !(audio is Sound)) return;
            checkingAudio=true;
            int version=audioVersion;
            bool checkLevel=folded;
            Task.Run(delegate {
                bool? mic=null;
                Sound speaker=null;
                try {
                    mic=Sound.DefaultMicMuted();
                    if(checkLevel) {speaker=new Sound();speaker.Update();}
                } catch(Exception) {speaker=null;}
                if(Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(new Action(delegate {
                    checkingAudio=false;
                    if(quitting) return;
                    if(speaker!=null && version==audioVersion)
                        ObserveVolume(speaker.Ready,speaker.Level,speaker.Muted,false);
                    if(activity.Microphone(mic)) FlashIsland();
                }),DispatcherPriority.Background);
            });
        }

        void AddIsland(double width)
        {
            minIsland=width;
            requestedWidth=width;
            island=new IslandView();
            islandButton=UI.Button(island,"Dynamic Island",OpenIsland,Double.NaN,42,UI.Clear,22);
            islandButton.PreviewMouseWheel+=IslandWheel;
            capsule=UI.Glass(islandButton,false,true);
            capsule.Tag="home";
            capsule.Width=width+14;
            capsule.SizeChanged+=delegate {if(!quitting && !folded) frost.Request();};
            islands.Children.Add(capsule);
        }

        void SizeIsland(double padding)
        {
            // Reserve headroom in the transparent host once. Only the visible
            // pill and the adjacent groups move, never the HWND on each frame.
            double baseWidth=islands.DesiredSize.Width;
            double extra=Math.Min(264-minIsland,Math.Max(0,area.Width-padding-baseWidth-2));
            maxIsland=minIsland+extra;
            double left=0;
            foreach(GlassSurface pane in islands.Children) {
                if(pane==capsule) break;
                left+=pane.DesiredSize.Width;
            }
            centerBias=(baseWidth-capsule.DesiredSize.Width)/2-left;
            if(!folded) Width=expandedWidth=Math.Min(area.Width,baseWidth+extra+padding);
            PresentIsland(DateTime.Now,false);
            islands.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        }

        void PresentIsland(DateTime now,bool animate)
        {
            if(island==null || quitting) return;
            var frame=activity.Current(focusTimer,now);
            string stamp=now.ToString("HH:mm",CultureInfo.InvariantCulture);
            if(peek!=null) peek.Present(frame,stamp,Math.Min(238,Width-24),activity.MicMuted==true,animate);
            if(folded) return;

            double desired=frame.Kind==ActivityKind.Clock?minIsland:
                frame.Kind==ActivityKind.Media?264:frame.Kind==ActivityKind.Focus?196:
                frame.Kind==ActivityKind.Volume?210:238;
            double next=Math.Min(maxIsland,desired);
            if(frame.Kind==ActivityKind.Typing || (animate && (islands.IsMouseCaptureWithin || (islands.IsMouseOver && !capsule.IsMouseOver))))
                next=requestedWidth;
            if(Math.Abs(requestedWidth-next)>0.1) {
                double from=capsule.Width;
                requestedWidth=next;
                capsule.Width=next+14;
                if(animate && UI.Motion && capsule.IsVisible) {
                    var tween=new DoubleAnimation(from,next+14,TimeSpan.FromMilliseconds(next+14>from?260:195)) {
                        EasingFunction=new CubicEase {EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
                    };
                    capsule.BeginAnimation(WidthProperty,tween);
                } else capsule.BeginAnimation(WidthProperty,null);
                islands.InvalidateMeasure();
            }
            island.Present(frame,stamp,next,activity.MicMuted==true,animate);
            string tip="Dynamic Island · "+frame.Title+" "+frame.Detail;
            if((string)islandButton.ToolTip!=tip) {
                islandButton.ToolTip=tip;
                AutomationProperties.SetName(islandButton,tip);
            }
        }

        void IslandWheel(object sender,MouseWheelEventArgs e)
        {
            AdjustVolume(2*Math.Sign(e.Delta));
            e.Handled=true;
        }

        void OpenIsland()
        {
            if(folded || folding) Reveal();
            Toggle("home");
        }

        void FoldedHint()
        {
            if(peek!=null) {
                barSurface.Reset();
                barSurface.Child=islands;
                peek=null;
            }
            Height=6;
            var hint=UI.Box(null,"#DCC7A3FF",2);
            hint.Width=76;hint.Height=3;hint.VerticalAlignment=VerticalAlignment.Center;
            Content=hint;Width=112;Place();
        }

        void FlashIsland()
        {
            if(quitting) return;
            if(folding) {notifyAfterFold=true;return;}
            if(folded) {
                peekUntil=activity.Now+TimeSpan.FromSeconds(3);
                if(peek==null) {
                    peek=new IslandView();
                    Width=Math.Min(262,area.Width);
                    Height=60;
                    var open=UI.Button(peek,"Open Dynamic Island",OpenIsland,Double.NaN,42,UI.Clear,21);
                    open.Focusable=false;
                    open.PreviewMouseWheel+=IslandWheel;
                    var shell=UI.Glass(open,false,true);
                    shell.VerticalAlignment=VerticalAlignment.Center;
                    // Reuse the dock's rounded backdrop and reveal animation
                    // while the rest of the bar is detached.
                    barSurface.Child=shell;
                    Content=barSurface;Place();
                    barSurface.Transition(true);
                } else if(!barSurface.IsHitTestVisible) {
                    barSurface.Transition(true);
                }
            } else {
                DateTime until=DateTime.UtcNow.AddSeconds(3);
                if(keepOpen<until) keepOpen=until;
            }
            PresentIsland(DateTime.Now,true);
        }

        void RefreshIslandPanel()
        {
            if(page!="home" || refreshIslandPanel==null || flyout==null) return;
            refreshIslandPanel();
            var current=flyout;
            Dispatcher.BeginInvoke(new Action(delegate {
                if(flyout!=current || page!="home" || current.IsMouseCaptureWithin) return;
                current.SetBody(current.Body,area);
                PositionPanel();
            }),DispatcherPriority.Loaded);
        }

        internal void ReceiveActivity(IslandSignal signal)
        {
            if(signal==null || quitting) return;
            activity.Receive(signal);
            RefreshIslandPanel();
            if(signal.Finished || signal.State=="review" || signal.State=="start") FlashIsland();
            else PresentIsland(DateTime.Now,true);
        }
    }
}
