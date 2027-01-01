using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        TextBox query;
        DateTime month=new DateTime(DateTime.Today.Year,DateTime.Today.Month,1);

        bool smallPane {get {return area.Width<360 || area.Height<335;}}
        double PaneMargin {get {return smallPane?8:15;}}
        double PanelWidth(string kind)
        {
            double ideal=kind=="apps" || kind=="tasks"?500:kind=="home"?502:395;
            return Math.Max(1,Math.Min(area.Width-2*PaneMargin-2,ideal));
        }
        // Reserve space for the bar, outer margins and the pane's padding.
        double PanelSpace {get {return Math.Max(1,Math.Floor(area.Height-78-2*PaneMargin-(smallPane?20:34)));}}

        internal GlassSurface PageContent(string kind)
        {
            refreshPage=null;refreshSwitcher=null;refreshVolume=null;refreshQuick=null;activeResults=null;
            refreshIslandPanel=null;updateActivityRows=null;discordIdInput=null;
            FrameworkElement content;
            switch(kind) {
                case "apps": content=Applications();break;
                case "tasks": content=Switcher();break;
                case "home": content=Home();break;
                case "system": content=Monitor();break;
                case "discord": content=DiscordPanel();break;
                default: content=Quick();break;
            }
            var surface=UI.Glass(content,true);
            surface.Width=PanelWidth(kind);
            if(smallPane) {
                surface.Padding=new Thickness(10,9,10,9);
                surface.CornerRadius=new CornerRadius(23);
            }
            surface.MaxHeight=PanelSpace+(smallPane?20:34);
            surface.Margin=new Thickness(PaneMargin);
            return surface;
        }
        FrameworkElement Heading(string title,FrameworkElement extra=null)
        {
            var h=UI.Between(UI.Text(title,area.Width<380?17:20,UI.Ink,true),UI.Row(extra,UI.Space(6),UI.Small("\uE711","Close",Dismiss)));
            h.Margin=new Thickness(4,0,0,PanelSpace<250?5:11);return h;
        }
        FrameworkElement TitleLine(string name,string note)
        {
            var row=UI.Between(UI.Text(name,13,UI.Ink,true),UI.Text(note,12,UI.Dim));
            row.Margin=new Thickness(5,13,5,8);return row;
        }
        FrameworkElement Calendar(bool shortView)
        {
            var prev=UI.Small("\uE76B","Previous month",()=>MoveMonth(-1),29);
            var next=UI.Small("\uE76C","Next month",()=>MoveMonth(1),29);
            prev.IsEnabled=month.Year>1 || month.Month>1;
            next.IsEnabled=month.Year<9999 || month.Month<12;
            var label=UI.Text(month.ToString("MMMM yyyy",CultureInfo.InvariantCulture),14,UI.Ink,true);
            var header=UI.Between(label,UI.Row(prev,next));
            double height=shortView?Math.Max(112,PanelSpace-94):185;
            var grid=new UniformGrid{Columns=7,Rows=7,Height=height};
            foreach(string d in new[]{"M","T","W","T","F","S","S"}) {
                var t=UI.Text(d,11,UI.Dim,true); t.TextAlignment=TextAlignment.Center;
                grid.Children.Add(t);
            }
            int weekday=((int)month.DayOfWeek+6)%7;
            for(int i=0;i<42;i++) {
                if(month==new DateTime(9999,12,1) && i-weekday>=31) {
                    grid.Children.Add(UI.Space(0));continue;
                }
                var day=month.AddDays(i-weekday);
                bool today=day==DateTime.Today;
                var num=UI.Text(day.Day.ToString(),12,today?"#251038":day.Month==month.Month?UI.Ink:"#B4A6C8",today);
                num.TextAlignment=TextAlignment.Center;
                var cell=UI.Box(num,today?UI.Lilac:UI.Clear,14);
                cell.Height=cell.Width=Math.Min(25,Math.Floor(height/7));grid.Children.Add(cell);
            }
            return UI.Inset(UI.Col(header,grid),21,shortView?6:12);
        }
        void MoveMonth(int offset)
        {
            if((month.Year==1 && month.Month==1 && offset<0) ||
               (month.Year==9999 && month.Month==12 && offset>0)) return;
            month=month.AddMonths(offset);
            ShowPage("home");
        }
        FrameworkElement Home()
        {
            bool stacked=PanelWidth("home")<480;
            bool shortView=PanelSpace<300;
            var label=UI.Text(focusTimer.Display,shortView?31:38,UI.Ink,true);
            label.TextAlignment=TextAlignment.Center;
            var caption=UI.Text(focusTimer.Finished?"Time’s up":focusTimer.Running?"Focusing":focusTimer.Paused?"Paused":"Focus timer",14,UI.Dim,true);caption.TextAlignment=TextAlignment.Center;
            var presets=UI.Row();presets.HorizontalAlignment=HorizontalAlignment.Center;
            foreach(int length in new[]{15,25,45}) {
                int n=length;
                var l=UI.Text(n+"m",12,n==focusTimer.Minutes?UI.Lilac:UI.Dim,true);l.TextAlignment=TextAlignment.Center;
                var b=UI.Button(l,n+" minutes",delegate {
                    focusTimer.Reset(n);Clock();ShowPage("home");
                },46,29,n==focusTimer.Minutes?"#45A86DFF":UI.Clear,14);
                presets.Children.Add(b);
            }
            var play=UI.Button(UI.Glyph(focusTimer.Running?"\uE769":"\uE768",18,"#230D34"),
                focusTimer.Running?"Pause":focusTimer.Paused?"Resume":"Start timer",delegate {
                    focusTimer.Toggle();Clock();ShowPage("home");
                },56,38,UI.Lilac,19);
            var reset=UI.Small("\uE72C","Reset timer",delegate{
                focusTimer.Reset(focusTimer.Minutes);Clock();ShowPage("home");
            },38,UI.Faint);
            var controls=UI.Row(play,UI.Space(8),reset);controls.HorizontalAlignment=HorizontalAlignment.Center;
            var timer=UI.Inset(UI.Col(caption,UI.Space(0,shortView?2:5),label,UI.Space(0,shortView?3:8),
                presets,UI.Space(0,shortView?6:stacked?12:21),controls),21,shortView?6:10,true);
            refreshPage=delegate {
                label.Text=focusTimer.Display;
                if(updateActivityRows!=null) updateActivityRows();
            };
            var today=UI.Button(UI.Text("Today",13,UI.Lilac,true),"Go to today",delegate {
                month=new DateTime(DateTime.Today.Year,DateTime.Today.Month,1);ShowPage("home");
            },49,32);
            FrameworkElement body;
            var calendar=Calendar(shortView);
            if(stacked) {
                body=UI.Col(timer,UI.Space(0,10),calendar);
            } else {
                var grid=UI.Layer(calendar,timer);
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.25,GridUnitType.Star)});
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(10)});
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                Grid.SetColumn(timer,2);
                body=grid;
            }
            string title=DateTime.Today.ToString(stacked?"ddd, MMM d":"dddd, MMMM d",CultureInfo.InvariantCulture);
            return UI.Sheet(Heading(title,today),UI.Scroll(UI.Col(ActivityRows(),body)));
        }
        FrameworkElement Setting(string symbol,string name,string target)
        {
            var icon=UI.Glyph(symbol,19,UI.Lilac);
            var t=UI.Text(name,12,UI.Ink,true); t.TextAlignment=TextAlignment.Center;
            var b=UI.Button(UI.Col(icon,UI.Space(0,6),t),name,()=>Settings(target),Double.NaN,68,UI.Faint,14);
            b.Margin=new Thickness(3);
            return b;
        }
        Action refreshQuick;
        FrameworkElement ToggleRow(string title,string symbol,Func<bool> getValue,Action action)
        {
            var thumb=UI.Box(null,UI.Ink,7);
            thumb.Width=thumb.Height=13;
            var rail=UI.Box(thumb,UI.Clear,11,4);rail.Width=38;rail.Height=21;rail.Margin=new Thickness(8);
            var row=UI.Flexible(UI.Row(UI.Space(9),UI.Glyph(symbol,17,UI.Dim),UI.Space(12)),UI.Text(title,14),rail);
            var button=UI.Button(row,title,()=>{action();if(refreshQuick!=null) refreshQuick();},Double.NaN,42);
            Action update=delegate {
                bool enabled=getValue();
                thumb.HorizontalAlignment=enabled?HorizontalAlignment.Right:HorizontalAlignment.Left;
                thumb.Background=UI.Brush(enabled?"#290E49":UI.Ink);
                rail.Background=UI.Brush(enabled?"#D5ACFF":"#70342949");
                rail.BorderBrush=UI.Brush(enabled?"#8BF4E9FF":"#72FFFFFF");
                rail.BorderThickness=new Thickness(1);
                rail.Padding=new Thickness(3);
                string name=title+(enabled?" · On":" · Off");
                button.ToolTip=name;
                System.Windows.Automation.AutomationProperties.SetName(button,name);
            };
            update();
            refreshQuick+=update;
            return button;
        }
        FrameworkElement Quick()
        {
            ReadVolume();
            var tiles=new UniformGrid{Rows=1,Columns=3};
            tiles.Children.Add(Setting("\uE774","Network","network-status"));
            tiles.Children.Add(Setting("\uE702","Bluetooth","bluetooth"));
            tiles.Children.Add(Setting("\uE7F4","Display","display"));
            var icon=UI.Glyph(SoundIcon(),18,UI.Lilac);
            var mute=UI.Button(icon,"Mute or unmute",()=>ReadVolume(null,true),36,36);
            var level=UI.Text("",13,UI.Ink,true);level.Width=42;level.TextAlignment=TextAlignment.Center;
            var slider=new Slider {Minimum=0,Maximum=100,Height=24,TickFrequency=1,
                IsMoveToPointEnabled=true,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(slider,"Playback volume");
            bool syncing=false;
            refreshVolume=delegate {
                syncing=true;
                try {
                    slider.IsEnabled=mute.IsEnabled=audio.Ready;
                    icon.Text=SoundIcon();
                    string hint=!audio.Ready?"No playback device":audio.Muted?"Unmute":"Mute";
                    mute.ToolTip=hint;
                    System.Windows.Automation.AutomationProperties.SetName(mute,hint);
                    level.Text=audio.Ready?audio.Level+"%":"—";
                    level.Opacity=audio.Muted?0.75:1;
                    if(!slider.IsMouseCaptureWithin) slider.Value=audio.Level;
                } finally {syncing=false;}
            };
            slider.ValueChanged+=delegate {
                if(!syncing && audio.Ready) ReadVolume((int)slider.Value);
            };
            slider.LostMouseCapture+=delegate {if(refreshVolume!=null) refreshVolume();};
            refreshVolume();
            var vol=UI.Inset(UI.Flexible(UI.Row(mute,UI.Space(4)),slider,
                UI.Row(UI.Space(7),level,UI.Small("\uE76C","Sound settings",()=>Settings("sound"),28))),14,5);
            var tint=GlassControl();
            var playing=ToggleRow("Show now playing","\uE8D6",()=>Profile.ShowMedia,delegate {
                Profile.ShowMedia=!Profile.ShowMedia;
                ConfigurePlayer();
                SaveNow();
            });
            var ai=ToggleRow("Detect AI activity","\uE945",()=>Profile.DetectAi,delegate {
                Profile.DetectAi=!Profile.DetectAi;
                ConfigureDetection();
                SaveNow();
            });
            var games=ToggleRow("Detect games","\uE7FC",()=>Profile.DetectGames,delegate {
                Profile.DetectGames=!Profile.DetectGames;
                ConfigureDetection();
                SaveNow();
            });
            var launch=ToggleRow("Start at sign-in","\uE7E8",()=>File.Exists(Profile.Link),delegate {
                Attempt(()=>Profile.SetStartup(!File.Exists(Profile.Link)));
            });
            var hide=ToggleRow("Hide when covered","\uE890",()=>Profile.AutoHide,delegate {
                Profile.AutoHide=!Profile.AutoHide;SaveNow();
            });
            var native=ToggleRow("Hide Windows taskbar","\uE7F4",()=>Profile.HideTaskbar,
                ()=>SetTaskbarHidden(!Profile.HideTaskbar));
            var top=ToggleRow("Place at top","\uE74A",()=>Profile.AtTop,delegate {
                Profile.AtTop=!Profile.AtTop;SaveNow();Place();if(flyout!=null) PositionPanel();
            });
            bool narrow=area.Width<370;
            var exit=UI.Button(UI.Row(UI.Space(10),UI.Glyph("\uE7E8",14,"#FFE0E2"),UI.Space(8),UI.Text(narrow?"Exit":"Exit ReWindow",13,"#FFE0E2",true)),"Exit ReWindow",Close,narrow?72:128,36,"#599F3047");
            var more=UI.Button(UI.Row(UI.Space(10),UI.Glyph("\uE713",16),UI.Space(8),UI.Text(narrow?"Settings":"Windows Settings",13)),"Windows Settings",()=>Settings(""),narrow?98:146,36);
            var footer=UI.Between(more,exit);
            footer.Margin=new Thickness(0,10,0,0);
            var status=hasMeters?null:UI.Button(UI.Row(UI.Space(9),UI.Glyph("\uE950",17,UI.Dim),UI.Space(12),
                UI.Text("Performance",14)),"Performance",()=>ShowPage("system"));
            var content=UI.Col(tiles,UI.Space(0,8),vol,status,TitleLine("ReWindow",""),tint,playing,ai,games,
                DiscordRow(),launch,native,hide,top);
            if(PanelSpace<180) {
                content.Children.Add(footer);
                return UI.Sheet(Heading("Quick settings"),UI.Scroll(content));
            }
            return UI.Sheet(Heading("Quick settings"),UI.Scroll(content),footer);
        }
        Button GlassChoice(bool violet)
        {
            string label=violet?"Violet":"Frost";
            var check=UI.Glyph("",13);
            var style=UI.Row(check,UI.Space(7),UI.Text(label,13,UI.Ink,true));
            style.HorizontalAlignment=HorizontalAlignment.Center;
            var shell=UI.Box(style,UI.Clear,17);
            var button=UI.Button(shell,label+" glass",delegate {
                if(Profile.VioletGlass==violet) return;
                Profile.VioletGlass=violet;
                SaveNow();
                RefreshGlass();
                if(refreshQuick!=null) refreshQuick();
            },Double.NaN,34,UI.Clear,17);
            shell.BorderThickness=new Thickness(1);
            Action update=delegate {
                bool selected=Profile.VioletGlass==violet;
                check.Text=selected?"\uE73E":"\uECCA";
                shell.Background=UI.Brush(selected?"#676541A6":"#190E0718");
                shell.BorderBrush=UI.Brush(selected?"#BCFFFFFF":"#36FFFFFF");
                System.Windows.Automation.AutomationProperties.SetName(button,label+" glass"+(selected?" · Selected":""));
            };
            update();refreshQuick+=update;
            button.Margin=new Thickness(3,0,3,0);
            return button;
        }

        void RefreshGlass()
        {
            // Do not rebuild a pane while a slider has the mouse captured.
            foreach(GlassSurface island in islands.Children) island.InvalidateVisual();
            if(flyout!=null) flyout.Body.InvalidateVisual();
        }

        // Use more of the slider's physical travel for light blur. Count in
        // integer tenths to avoid accumulating floating point rounding errors.
        static readonly float[] BlurSteps=MakeBlurSteps();
        static float[] MakeBlurSteps()
        {
            var steps=new List<float>();
            for(int n=0;n<=Profile.MaxSigma*10;n+=n<20?1:n<80?5:10)
                steps.Add(n/10f);
            return steps.ToArray();
        }

        FrameworkElement GlassSlider(string name,int min,int max,int initial,Func<int,string> format,Action<int> change)
        {
            var value=UI.Text(format(initial),13,UI.Ink,true);
            var slider=new Slider {Minimum=min,Maximum=max,Value=initial,TickFrequency=1,
                SmallChange=1,IsMoveToPointEnabled=true,IsSnapToTickEnabled=true,Height=24};
            System.Windows.Automation.AutomationProperties.SetName(slider,name);
            System.Windows.Automation.AutomationProperties.SetHelpText(slider,format(initial));
            slider.ValueChanged+=delegate {
                int amount=(int)slider.Value;
                value.Text=format(amount);
                System.Windows.Automation.AutomationProperties.SetHelpText(slider,value.Text);
                change(amount);
                QueueSave();
            };
            slider.LostMouseCapture+=delegate {if(saveTimer.IsEnabled) SaveNow();};
            return UI.Col(UI.Between(UI.Text(name,13,UI.Ink,true),value),UI.Space(0,3),slider);
        }
        FrameworkElement GlassControl()
        {
            if(!UI.Transparency) return null;
            var transparency=GlassSlider("Transparency",100-Profile.MaxTint,100-Profile.MinTint,
                100-Profile.GlassTint,p=>p+"%",p=>{Profile.GlassTint=100-p;RefreshGlass();});
            int index=Enumerable.Range(0,BlurSteps.Length).OrderBy(i=>Math.Abs(BlurSteps[i]-Profile.BlurSigma)).First();
            var blur=GlassSlider("Gaussian blur",0,BlurSteps.Length-1,index,
                i=>BlurSteps[i].ToString("0.#",CultureInfo.CurrentCulture)+" px",
                i=>{Profile.BlurSigma=BlurSteps[i];frost.RefreshBlur();});
            var choices=new UniformGrid {Rows=1,Columns=2};
            choices.Children.Add(GlassChoice(true));
            choices.Children.Add(GlassChoice(false));
            var box=UI.Inset(UI.Col(choices,UI.Space(0,10),transparency,UI.Space(0,6),blur),20,12);
            box.Margin=new Thickness(0,0,0,4);
            return box;
        }
        FrameworkElement Monitor()
        {
            var c=UI.Text("",15,UI.Ink,true);
            var r=UI.Text("",15,UI.Ink,true);
            var detail=UI.Text("",12,UI.Dim);
            var body=UI.Col();
            var fills=new List<Border>();
            foreach(bool processor in new[]{true,false}) {
                var fill=UI.Box(null,processor?UI.Lilac:UI.Orchid,4);
                fill.HorizontalAlignment=HorizontalAlignment.Left;
                fills.Add(fill);
                var rail=UI.Box(fill,"#21FFFFFF",4);rail.Height=7;
                rail.SizeChanged+=delegate {fill.Width=rail.ActualWidth*(processor?Windows.Cpu:Windows.Ram)/100.0;};
                var row=UI.Between(UI.Text(processor?"Processor":"Memory",16,UI.Ink,true),processor?c:r);
                var sub=processor?UI.Text(Environment.ProcessorCount+" logical processors",12,UI.Dim):detail;
                body.Children.Add(UI.Inset(UI.Col(row,UI.Space(0,12),rail,UI.Space(0,8),sub),16,15));
                body.Children.Add(UI.Space(0,10));
            }
            refreshPage=delegate {
                c.Text=Windows.Cpu+"%";r.Text=Windows.Ram+"%";
                detail.Text=String.Format("{0:F1} of {1:F1} GB used",Windows.UsedRam,Windows.TotalRam);
                fills[0].Width=((Border)fills[0].Parent).ActualWidth*Windows.Cpu/100.0;
                fills[1].Width=((Border)fills[1].Parent).ActualWidth*Windows.Ram/100.0;
            };
            refreshPage();
            var open=UI.Button(UI.Row(UI.Space(12),UI.Glyph("\uE8A7",15,UI.Lilac),UI.Space(10),UI.Text("Open Task Manager",14,UI.Lilac,true)),
                "Open Task Manager",()=>Open(()=>Process.Start(Path.Combine(Environment.SystemDirectory,"Taskmgr.exe"))));
            body.Children.Add(open);
            return UI.Sheet(Heading("Performance"),UI.Scroll(body));
        }
    }
}
