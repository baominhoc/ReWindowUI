using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        Action updateActivityRows;
        Action<Transport> transportOverride=null;

        FrameworkElement ActivityRows()
        {
            var rows=UI.Col();
            refreshIslandPanel=delegate {
                if(rows.IsMouseCaptureWithin) { activityRefreshPending=true;return; }
                activityRefreshPending=false;
                rows.Children.Clear();
                updateActivityRows=null;
                foreach(var signal in new[]{activity.Ai,activity.Build,activity.Game}) {
                    if(signal==null) continue;
                    rows.Children.Add(SignalRow(signal));
                    rows.Children.Add(UI.Space(0,9));
                }
                if(activity.Media!=null) {
                    rows.Children.Add(PlayingRow(activity.Media));
                    rows.Children.Add(UI.Space(0,9));
                }
                if(updateActivityRows!=null) updateActivityRows();
            };
            refreshIslandPanel();
            return rows;
        }

        FrameworkElement SignalRow(IslandSignal signal)
        {
            var item=signal.Describe(activity.Now);
            var title=UI.Text(item.Title,14,UI.Ink,true);
            var detail=UI.Text(item.Detail,12,UI.Dim);
            var chip=UI.Box(UI.Glyph(item.Symbol,18,item.Accent),"#26FFFFFF",18);
            chip.Width=chip.Height=36;
            var close=UI.Small("\uE711","Dismiss "+item.Title,delegate {
                activity.Clear(item.Kind);
                RefreshIslandPanel();
                PresentIsland(DateTime.Now,true);
            });
            var actions=UI.Row();
            if(signal.Kind==ActivityKind.Game && !signal.Finished && area.Width>=430)
                actions.Children.Add(UI.Small("\uE950","Game performance",()=>ShowPage("system")));
            if(signal.Target!=null && area.Width>=390) {
                string destination=signal.Target.Game??signal.Target.App;
                actions.Children.Add(UI.Small("\uE8A7","Switch to "+destination,delegate {
                    var target=signal.Target;
                    if(!Windows.StillOpen(target)) {Toggle("tasks");return;}
                    Open(()=>Windows.Switch(new TaskItem {Handle=target.Handle,Pid=target.Pid},false));
                }));
            } else if(signal.Urgent && area.Width>=390) {
                actions.Children.Add(UI.Small("\uE7C4","Find an open window",()=>Toggle("tasks")));
            }
            actions.Children.Add(close);
            var row=UI.Flexible(UI.Row(chip,UI.Space(11)),UI.Col(title,detail),actions);
            if(signal.Label.Length>0) row.ToolTip=signal.Label;
            updateActivityRows+=delegate {
                detail.Text=signal.Describe(activity.Now).Detail;
                detail.Visibility=detail.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            };
            return UI.Inset(row,16,11,true);
        }

        static string ElapsedText(TimeSpan value)
        {
            return value.TotalHours>=1?
                ((int)value.TotalHours).ToString(CultureInfo.InvariantCulture)+value.ToString(@"\:mm\:ss",CultureInfo.InvariantCulture):
                value.ToString(@"m\:ss",CultureInfo.InvariantCulture);
        }

        void TransportClick(Transport command)
        {
            if(transportOverride!=null) {transportOverride(command);return;}
            if(mediaSession==null) return;
            mediaSession.Control(command,delegate {
                activity.Notify(new IslandItem(ActivityKind.Error,"Player unavailable",
                    "Try again in the player","\uE7BA","#FFCF94","Player"),3);
                FlashIsland();
            });
        }

        FrameworkElement PlayingRow(MediaInfo media)
        {
            var title=UI.Text(media.Title,15,UI.Ink,true);
            var subtitle=UI.Text(String.IsNullOrWhiteSpace(media.Artist)?
                (media.Playing?"Now playing":"Paused"):media.Artist,12,UI.Dim);
            var notes=UI.Box(UI.Glyph("\uE8D6",20,UI.Lilac),"#427556DF",13);
            notes.Width=notes.Height=42;
            var previous=UI.Small("\uE892","Previous track",()=>TransportClick(Transport.Previous));
            var toggle=UI.Button(UI.Glyph(media.Playing?"\uE769":"\uE768",16,"#1B1033"),
                media.Playing?"Pause media":"Play media",()=>TransportClick(Transport.PlayPause),38,38,UI.Lilac,19);
            var next=UI.Small("\uE893","Next track",()=>TransportClick(Transport.Next));
            previous.IsEnabled=media.CanPrevious;
            toggle.IsEnabled=media.CanToggle;
            next.IsEnabled=media.CanNext;
            foreach(var btn in new[]{previous,toggle,next}) if(!btn.IsEnabled) btn.Opacity=0.38;
            var controls=UI.Row(previous,toggle,next);
            bool small=PanelWidth("home")<400;
            var info=UI.Flexible(UI.Row(notes,UI.Space(11)),UI.Col(title,subtitle),small?null:controls);
            info.ToolTip=media.Title;
            if(small) {controls.HorizontalAlignment=HorizontalAlignment.Center;controls.Margin=new Thickness(0,6,0,0);}
            var card=UI.Col(info,small?controls:null);
            var current=UI.Text("",11,UI.Dim);
            var length=UI.Text("",11,UI.Dim);
            var fill=UI.Box(null,UI.Lilac,2);fill.HorizontalAlignment=HorizontalAlignment.Left;
            var track=UI.Box(fill,"#33FFFFFF",2);
            track.Height=4;track.Margin=new Thickness(9,0,9,0);
            var progress=UI.Flexible(current,track,length);
            progress.Margin=new Thickness(1,9,1,0);
            card.Children.Add(progress);
            Action position=delegate {
                var live=activity.Media;
                if(live==null || live.Duration<=TimeSpan.Zero) {progress.Visibility=Visibility.Collapsed;return;}
                progress.Visibility=Visibility.Visible;
                var value=live.At(DateTimeOffset.UtcNow);
                current.Text=ElapsedText(value);length.Text=ElapsedText(live.Duration);
                fill.Width=track.ActualWidth*Math.Min(1,Math.Max(0,value.TotalSeconds/live.Duration.TotalSeconds));
            };
            updateActivityRows+=position;
            track.SizeChanged+=delegate {position();};
            return UI.Inset(card,19,13,true);
        }
    }
}
