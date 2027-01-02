using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReWindow
{
    internal sealed partial class Dock : Window
    {
        readonly DispatcherTimer edge=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(160) };
        readonly DispatcherTimer health=new DispatcherTimer { Interval=TimeSpan.FromSeconds(2) };
        readonly DispatcherTimer tick=new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
        readonly Taskbar taskbar=new Taskbar();
        bool rendered;
        readonly StackPanel islands=UI.Row();
        readonly RevealMotion barSurface=new RevealMotion(0.965,48,true);
        readonly FrostLayer frost;
        readonly List<TaskItem> tasks=new List<TaskItem>();
        readonly TextBlock cpu=UI.Text("",13,UI.Ink,true), ram=UI.Text("",13,UI.Ink,true);
        readonly Meter cpuRing=new Meter("\uE950",UI.Lilac), ramRing=new Meter("\uE977",UI.Orchid);
        readonly TextBlock sound=UI.Glyph("\uE995",17), net=UI.Glyph("\uE839",17);
        List<LaunchItem> apps=new List<LaunchItem>();
        List<LaunchItem> pins=new List<LaunchItem>();
        bool loaded, folding, folded, quitting, started, notifyAfterFold;
        bool tasksDirty;
        double dpi=1;
        double expandedWidth=600;
        Rect area=SystemParameters.WorkArea;
        IntPtr lastFocus;
        DateTime keepOpen=DateTime.UtcNow.AddSeconds(10);
        PopupWindow flyout, outgoing;
        readonly List<PopupWindow> idlePanels=new List<PopupWindow>(2);
        string page, pageAtPress;
        readonly Action toggleDesktop, persist;
        readonly DispatcherTimer saveTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(280)};
        readonly IPlayback audio;
        readonly NetworkStatus network;
        Action refreshVolume;
        Action refreshPage;
        readonly FocusTimer focusTimer=new FocusTimer();
        DateTime clockDate=DateTime.Today;
        internal const double BarHeight=54, MarginToEdge=12;

        public Dock() : this(Windows.ToggleDesktop) { monitorDesktop=true; }

        internal Dock(Action toggleDesktop,IPlayback playback=null,Action save=null)
        {
            this.toggleDesktop=toggleDesktop;
            persist=save??Profile.Save;
            saveTimer.Tick+=delegate { SaveNow(); };
            audio=playback??new Sound();
            network=new NetworkStatus(Dispatcher,online=>net.Text=online?"\uE839":"\uE774");
            Title="ReWindow";
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true;
            Background=System.Windows.Media.Brushes.Transparent;
            Topmost=true; ShowInTaskbar=false; ShowActivated=false;
            UseLayoutRounding=true; SnapsToDevicePixels=true;
            Width=600; Height=BarHeight+2*MarginToEdge;
            barSurface.Child=islands;
            Content=barSurface;
            frost=new FrostLayer(this,barSurface);
            islands.HorizontalAlignment=HorizontalAlignment.Center;
            // Only the buttons on the dock are non-activating. Leave text
            // input and keyboard navigation inside the popup unchanged.
            var buttonStyle=new Style(typeof(Button));
            buttonStyle.Setters.Add(new Setter(FocusableProperty,false));
            islands.Resources.Add(typeof(Button),buttonStyle);
            islands.PreviewMouseDown+=delegate { pageAtPress=page; };
            islands.AddHandler(Mouse.MouseUpEvent,new MouseButtonEventHandler(delegate {pageAtPress=null;}),true);
            MouseEnter+=delegate { if((folded && peek==null) || folding) Reveal(); };
            islands.MouseRightButtonUp+=delegate(object s,MouseButtonEventArgs e) { if(!e.Handled) Toggle("quick"); };
            SourceInitialized+=delegate {
                Windows.ToolWindow(this,false);
                IslandMessages.Listen(this);
                dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
                if(monitorDesktop) InstallRecovery();
            };
            Loaded+=delegate {
                Start();
            };
            ContentRendered+=delegate { rendered=true; SyncTaskbar(); };
            Closing+=delegate {quitting=true;};
            Closed+=delegate {
                quitting=true; RestoreTaskbar(); Dismiss();
                StopGameStats();
                if(mediaSession!=null) mediaSession.Dispose();
                if(discord!=null) discord.Dispose();
                if(outgoing!=null) outgoing.Close();
                foreach(var popup in idlePanels.ToArray()) popup.Close();
                edge.Stop();health.Stop();tick.Stop();
                if(saveTimer.IsEnabled) SaveNow();
                network.Dispose();
                catalog.Dispose();
            };
        }

        internal void SyncTaskbar()
        {
            taskbar.Sync(rendered && !quitting && IsVisible && WindowState!=WindowState.Minimized && Profile.HideTaskbar);
        }

        internal void RestoreTaskbar() {taskbar.Sync(false);}

        internal void SetTaskbarHidden(bool hide)
        {
            Profile.HideTaskbar=hide;
            SyncTaskbar();
            SaveNow();
            if(refreshQuick!=null) refreshQuick();
        }

        void Start()
        {
            if(started) return;
            started=true;
            network.Start();
            Windows.ReadStats(); Clock(); BuildBar();
            edge.Tick+=delegate {CheckEdge();};
            health.Tick+=delegate {
                if(monitorDesktop) CheckHost();
                if(!folded || flyout!=null) RefreshTasks();
            };
            tick.Tick+=delegate {Clock();if(!folded) PollTyping();PollAudioState();PollActivity();PollGameStats();};
            edge.Start();health.Start();tick.Start();
            Dispatcher.BeginInvoke(new Action(RefreshTasks),DispatcherPriority.Background);
            PollTyping();
            CatalogIfNeeded();
            StartIsland();
            ConfigureDiscord();
        }

        internal void SetApps(List<LaunchItem> all)
        {
            if(quitting) return;
            apps=all; loaded=true;
            if(!Profile.SavedPins) {
                pins=new List<LaunchItem>();
                foreach(string key in new[]{"Microsoft.Windows.Explorer","MSEdge","notepad.exe","Microsoft.WindowsCalculator_"}) {
                    var found=all.FirstOrDefault(a=>a.Id.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0);
                    if(found!=null) pins.Add(found);
                }
            } else pins=Profile.Pins.Select(id=>all.FirstOrDefault(a=>String.Equals(a.Id,id,StringComparison.OrdinalIgnoreCase))).Where(x=>x!=null).ToList();
            BuildBar();
            if(page=="apps") ShowPage("apps");
        }

        void Pin(LaunchItem entry)
        {
            if(pins.Contains(entry)) pins.Remove(entry);
            else {
                if(pins.Count>=8) {Notify("Unpin an app first. The bar holds eight pins.");return;}
                pins.Add(entry);
            }
            SavePins();
        }
        void SavePins()
        {
            Profile.Pins=pins.Select(p=>p.Id).ToList();
            Profile.SavedPins=true;
            SaveNow();
            BuildBar();
            if(page=="apps") ShowPage("apps");
        }
        void MovePin(LaunchItem app,int visibleCount,double displacement)
        {
            int from=pins.IndexOf(app);
            int last=Math.Min(visibleCount,pins.Count)-1;
            if(from<0 || from>last) return;
            int offset=(int)Math.Round(displacement/IconPitch,MidpointRounding.AwayFromZero);
            int to=Math.Min(last,Math.Max(0,from+offset));
            if(from==to) return;
            pins.RemoveAt(from);
            pins.Insert(to,app);
            SavePins();
        }
        Button PinButton(LaunchItem app,int count)
        {
            bool moving=false;
            double origin=0;
            var shift=new TranslateTransform();
            var btn=UI.Button(AppIcon(app,27),app.Title+" · Drag to move · Right-click to unpin",
                ()=>{ if(!moving) Open(app.Launch); },IconPitch,42,UI.Clear,17,true);
            btn.RenderTransform=shift;
            btn.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) {
                moving=false;origin=e.GetPosition(islands).X;
            };
            btn.PreviewMouseMove+=delegate(object sender,MouseEventArgs e) {
                if(!btn.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed) return;
                double dx=e.GetPosition(islands).X-origin;
                if(!moving && Math.Abs(dx)<SystemParameters.MinimumHorizontalDragDistance) return;
                moving=true;
                Panel.SetZIndex(btn,2);
                int i=pins.IndexOf(app);
                shift.X=Math.Max(-i*IconPitch,Math.Min((count-1-i)*IconPitch,dx));
                btn.Opacity=0.8;
            };
            btn.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e) {
                if(!moving) return;
                double displacement=shift.X;
                e.Handled=true;
                btn.ReleaseMouseCapture();
                MovePin(app,count,displacement);
            };
            btn.LostMouseCapture+=delegate { shift.X=0;btn.Opacity=1;Panel.SetZIndex(btn,0); };
            btn.MouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e) {e.Handled=true;Pin(app);};
            return btn;
        }
        void SaveNow()
        {
            saveTimer.Stop();
            Attempt(persist);
        }
        void QueueSave()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }
        void Attempt(Action action)
        {
            try { action(); } catch(Exception e) { Notify(e.Message); }
        }
        void Notify(string message)
        {
            Dismiss();
            MessageBox.Show(message,"ReWindow",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        void Open(Action action)
        {
            Dismiss();
            Attempt(action);
        }
        void Settings(string name)
        {
            Open(delegate { Process.Start(new ProcessStartInfo("ms-settings:"+name){UseShellExecute=true}); });
        }
        void RefreshTasks()
        {
            if(quitting) return;
            Windows.ReadStats();
            ReadVolume();
            cpu.Text=Windows.Cpu+"%"; ram.Text=Windows.Ram+"%";
            cpuRing.Value=Windows.Cpu; ramRing.Value=Windows.Ram;
            ApplyTasks(Windows.Tasks(),Windows.GetForegroundWindow());
        }

        void ApplyTasks(List<TaskItem> current,IntPtr focus)
        {
            // Keep visual order and item identity across focus and title changes.
            var byHandle=new Dictionary<IntPtr,TaskItem>(current.Count);
            foreach(var item in current) byHandle[item.Handle]=item;
            bool changed=false;
            for(int i=tasks.Count-1;i>=0;i--) {
                var old=tasks[i];
                TaskItem next;
                if(!byHandle.TryGetValue(old.Handle,out next) || old.Pid!=next.Pid) {
                    tasks.RemoveAt(i); changed=true;
                } else {
                    if(old.Title!=next.Title) {old.Title=next.Title;changed=true;}
                    if(old.Minimized!=next.Minimized) {old.Minimized=next.Minimized;changed=true;}
                    byHandle.Remove(old.Handle);
                }
            }
            foreach(var x in current) {
                if(byHandle.Remove(x.Handle)) {tasks.Add(x);changed=true;}
            }
            if(changed && refreshSwitcher!=null) refreshSwitcher();
            if(flyout!=null && flyout.IsActive) focus=lastFocus;
            tasksDirty|=changed || lastFocus!=focus;
            lastFocus=focus;
            if(tasksDirty && !islands.IsMouseCaptureWithin) {
                tasksDirty=false;
                BuildBar();
            }
        }
        string SoundIcon()
        {
            return !audio.Ready || audio.Muted || audio.Level==0?"\uE74F":audio.Level>65?"\uE995":audio.Level>32?"\uE994":"\uE993";
        }
        void Clock()
        {
            bool done=focusTimer.Advance();
            if(done) FlashIsland();
            var now=DateTime.Now;
            bool newDay=clockDate!=now.Date;
            if(newDay) {
                if(month.Month==clockDate.Month && month.Year==clockDate.Year)
                    month=new DateTime(now.Year,now.Month,1);
                clockDate=now.Date;
            }
            if(page=="home" && (done || newDay)) ShowPage("home");
            if(activity.Expire() || activityRefreshPending) RefreshIslandPanel();
            PresentIsland(now,true);
            if(refreshPage!=null) refreshPage();
        }

        void ReadVolume(int? level=null,bool toggle=false)
        {
            audio.Update(level,toggle);
            ObserveVolume(audio.Ready,audio.Level,audio.Muted,level.HasValue || toggle);
            sound.Text=SoundIcon();
            if(refreshVolume!=null) refreshVolume();
        }

        void AdjustVolume(int change)
        {
            // Hardware volume keys may have changed the level since the last tick.
            audio.Update();
            if(audio.Ready) ReadVolume(Math.Max(0,Math.Min(100,audio.Level+change)));
            else {
                sound.Text=SoundIcon();
                if(refreshVolume!=null) refreshVolume();
            }
        }

        void Place()
        {
            double centered=area.Left+(area.Width-Width)/2+(folded?0:centerBias);
            Left=Math.Round(Math.Max(area.Left,Math.Min(area.Right-Width,centered)));
            Top=Profile.AtTop?area.Top:area.Bottom-Height;
            if(!folded) {
                barSurface.RenderTransformOrigin=new Point(0.5,Profile.AtTop?0:1);
                frost.SetPanes(islands.Children.Cast<GlassSurface>().ToArray());
            } else if(peek!=null) {
                frost.SetPanes((GlassSurface)barSurface.Child);
            } else {
                frost.SetPanes();
            }
            if(flyout!=null && !flyout.IsMouseOver) PositionPanel();
        }
        void SetWorkArea(Rect next)
        {
            if(next.Width<1 || next.Height<1 || next==area) return;
            area=next;
            if(flyout!=null) flyout.TriggerX=null;
            if(!folded) BuildBar();
            if(folded || folding) Reveal(true);
            if(page!=null) ShowPage(page);
        }
        void CheckEdge()
        {
            if(quitting) return;
            if(displayChanged) {
                displayChanged=false;
                RecoverBar();
            }
            SetWorkArea(Windows.PrimaryWorkArea(dpi));
            if(overlay!=null) PositionGameHud();
            var focus=Windows.GetForegroundWindow();
            var p=Windows.Cursor(dpi);
            bool full=focus==IntPtr.Zero || focus==barHandle?wasFullscreen:
                (hudTarget!=null && hudTarget.Handle==focus) || Windows.Fullscreen(focus,area,dpi);
            if(CheckReveal(p,full)) return;
            if(!folded && !folding && flyout==null && outgoing==null && !islands.IsMouseCaptureWithin) {
                if(focus!=lastFocus || tasksDirty) ApplyTasks(Windows.Tasks(),focus);
            }
            if(flyout!=null || outgoing!=null || !Profile.AutoHide || islands.IsMouseCaptureWithin) return;
            var bounds=new Rect(Left,Top,Width,Height);
            if(folded) {
                // Return automatically when the window that covered the dock
                // moves away, even when the Windows taskbar is unavailable.
                double height=BarHeight+2*MarginToEdge;
                double x=area.Left+(area.Width-expandedWidth)/2+centerBias;
                var expanded=new Rect(Math.Max(area.Left,Math.Min(area.Right-expandedWidth,x)),
                    Profile.AtTop?area.Top:area.Bottom-height,expandedWidth,height);
                expanded.Inflate(-10,-9);
                if(peek!=null) {
                    if(activity.Now>=peekUntil && !bounds.Contains(p) && barSurface.IsHitTestVisible)
                        barSurface.Transition(false,FoldedHint);
                    return;
                }
                if(bounds.Contains(p) || !Windows.Overlaps(expanded,dpi)) Reveal();
                return;
            }
            if(folding || atRevealEdge || DateTime.UtcNow<keepOpen || bounds.Contains(p)) return;
            bounds.Inflate(-10,-9);
            if(!Windows.Overlaps(bounds,dpi)) return;
            Fold();
        }
        void Fold()
        {
            folding=true;
            barSurface.Transition(false,delegate {
                if(quitting || !folding) return;
                folding=false;
                if(new Rect(Left,Top,Width,Height).Contains(Windows.Cursor(dpi))) {
                    barSurface.Transition(true);
                    if(notifyAfterFold) {notifyAfterFold=false;FlashIsland();}
                    return;
                }
                // Resize only after the glass is out of view.
                folded=true;
                FoldedHint();
                if(notifyAfterFold) {notifyAfterFold=false;FlashIsland();}
            });
        }
        public void Reveal(bool recover=false)
        {
            if(quitting) return;
            keepOpen=DateTime.UtcNow.AddSeconds(4);
            bool reverse=folding;
            folding=false;notifyAfterFold=false;
            if(folded || peek!=null || Content!=barSurface || barSurface.Child!=islands) {
                barSurface.Reset();
                peek=null;
                barSurface.Child=islands;
                folded=false;Content=barSurface;Height=BarHeight+2*MarginToEdge;
                shownPins=null;
                RefreshTasks();BuildBar();
                if(started) PollTyping();
                reverse=true;
            }
            if(recover) {
                barSurface.Reset(true);
                Height=BarHeight+2*MarginToEdge;
                Width=expandedWidth;
                Place();
            } else if(reverse) barSurface.Transition(true);
            PresentIsland(DateTime.Now,!recover);
            RaiseDock();
        }
        void Toggle(string which)
        {
            // Deactivation may already have dismissed this page between
            // mouse-down and click. The very next press is free to reopen it.
            bool close=page==which || pageAtPress==which;
            pageAtPress=null;
            if(close) { Dismiss();return; }
            if(which=="tasks" || which=="minimized") RefreshTasks();
            if(which=="apps") CatalogIfNeeded();
            ShowPage(which);
        }
        void ClearPage()
        {
            page=null;refreshPage=null;refreshSwitcher=null;refreshVolume=null;refreshQuick=null;query=null;activeResults=null;refreshIslandPanel=null;
            updateActivityRows=null;activityRefreshPending=false;discordIdInput=null;
            flyout=null;
            HighlightPanel();
            keepOpen=DateTime.UtcNow.AddSeconds(1.2);
        }
        void Dismiss()
        {
            var old=flyout;
            if(old==null) return;
            ClearPage();
            if(outgoing!=null) ReleasePopup(outgoing);
            if(quitting || !old.IsVisible || !UI.Motion) { ReleasePopup(old);return; }
            outgoing=old;
            old.Transition(false,delegate {
                if(outgoing==old) ReleasePopup(old);
            });
        }
        void ReleasePopup(PopupWindow popup)
        {
            if(popup==outgoing) outgoing=null;
            if(quitting || idlePanels.Count>=2) { popup.Close();return; }
            popup.ReleaseBody();
            idlePanels.Add(popup);
        }
        PopupWindow CreatePopup(string which)
        {
            // One host for the active panel and one for the outgoing animation.
            // Reusing the layered windows bounds the number of compositor handles.
            if(idlePanels.Count!=0) {
                var reused=idlePanels[idlePanels.Count-1];
                idlePanels.RemoveAt(idlePanels.Count-1);
                reused.Prepare(which);
                return reused;
            }
            var popup=new PopupWindow(which);
            if(IsVisible) popup.Owner=this;
            popup.Deactivated+=delegate {
                if(flyout==popup) Dismiss();
            };
            popup.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if(flyout!=popup) { e.Handled=true;return; }
                if(e.Key==Key.Escape || (e.Key==Key.System && e.SystemKey==Key.F4)) {e.Handled=true;Dismiss();}
            };
            popup.Closed+=delegate {
                idlePanels.Remove(popup);
                if(outgoing==popup) outgoing=null;
                if(flyout==popup) ClearPage();
            };
            return popup;
        }
        void PositionPanel()
        {
            double x=Left+(Width-islands.DesiredSize.Width)/2;
            double anchor=Left+Width/2;
            double scale=islands.LayoutTransform.Value.M11;
            foreach(GlassSurface island in islands.Children) {
                if((string)island.Tag==page || (page=="tasks" && (string)island.Tag=="apps") ||
                    (page=="discord" && (string)island.Tag=="quick"))
                    anchor=x+island.DesiredSize.Width*scale/2;
                if(page=="minimized" && (string)island.Tag=="apps")
                    anchor=x+(island.DesiredSize.Width-island.Margin.Right-island.BorderThickness.Right-
                        island.Padding.Right-minimizedButton.Width/2)*scale;
                x+=island.DesiredSize.Width*scale;
            }
            if(flyout.TriggerX.HasValue) anchor=flyout.TriggerX.Value;
            flyout.Left=Math.Round(Math.Min(area.Right-flyout.Width,Math.Max(area.Left,anchor-flyout.Width/2)));
            flyout.Top=Profile.AtTop?area.Top+BarHeight+MarginToEdge-2:area.Bottom-BarHeight-MarginToEdge-flyout.Height+2;
            flyout.Anchor(anchor);
            if(capsule!=null) flyout.IslandWidth=capsule.Width;
        }
        internal void ShowPage(string which)
        {
            bool opening=which!=page;
            if(opening) {
                // At most one panel leaves while the next arrives. A rapid
                // second click can take the departing surface back mid-flight.
                var returning=outgoing!=null && outgoing.Page==which?outgoing:null;
                if(returning!=null) outgoing=null;
                Dismiss();
                flyout=returning??CreatePopup(which);
                if(returning==null && islands.IsMouseOver) {
                    var target=Mouse.DirectlyOver as DependencyObject;
                    while(target is Visual && target!=islands && !(target is Button))
                        target=VisualTreeHelper.GetParent(target);
                    var button=target as Button;
                    flyout.TriggerX=Left+(button!=null && islands.IsAncestorOf(button)
                        ?button.TranslatePoint(new Point(button.ActualWidth/2,0),this).X
                        :Mouse.GetPosition(this).X);
                }
            }
            bool preserve=which==page && query!=null;
            var priorIdField=preserve?discordIdInput:null;
            bool focusId=priorIdField!=null?priorIdField.IsKeyboardFocusWithin:Profile.DiscordId.Length==0;
            string saved=preserve?query.Text:"";
            int caret=preserve?query.SelectionStart:0,selection=preserve?query.SelectionLength:0;
            object selected=preserve && activeResults!=null?activeResults.SelectedItem:null;
            var previousScroll=!opening?UI.FindScroll(flyout.Body):null;
            double scrollOffset=previousScroll==null?0:previousScroll.VerticalOffset;
            page=which;refreshPage=null;query=null;
            if(opening) HighlightPanel();
            var body=PageContent(which);
            if(discordIdInput!=null && priorIdField!=null) {
                discordIdInput.Text=priorIdField.Text;
                discordIdInput.Select(priorIdField.SelectionStart,priorIdField.SelectionLength);
            }
            if(query!=null && preserve) {
                query.Text=saved;
                query.Select(caret,selection);
                if(selected!=null && activeResults!=null && activeResults.Items.Contains(selected))
                    activeResults.SelectedItem=selected;
            }
            flyout.SetBody(body,area);
            PositionPanel();
            if(opening && which=="system") PollGameStats();
            if(opening) {
                var popup=flyout;
                if(IsVisible && !popup.IsVisible) popup.Show();
                if(flyout!=popup) return;
                popup.Transition(true);
                if(popup.IsVisible && popup.ShowActivated) popup.Activate();
            }
            // Focusing a hidden WPF input registers deferred focus work that
            // can hold dismissed search results until this host is shown again.
            if(query!=null && flyout!=null && flyout.IsVisible && flyout.ShowActivated)
                (discordIdInput!=null && focusId?discordIdInput:query).Focus();
            if(scrollOffset>0) Dispatcher.BeginInvoke(new Action(delegate {
                if(flyout==null || flyout.Body!=body) return;
                var scroll=UI.FindScroll(body);
                if(scroll!=null) scroll.ScrollToVerticalOffset(scrollOffset);
            }),DispatcherPriority.Loaded);
        }
    }
}
