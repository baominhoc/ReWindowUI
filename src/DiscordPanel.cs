using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        DiscordPresence discord;
        TextBox discordIdInput;
        internal PresenceState DiscordState {get {return discord==null?PresenceState.Off:discord.State;}}

        void ConfigureDiscord()
        {
            if(discord!=null) { discord.Dispose();discord=null; }
            if(monitorDesktop && started && !quitting && Profile.ShareDiscord && DiscordPresence.ValidId(Profile.DiscordId))
                discord=new DiscordPresence(Profile.DiscordId,Profile.DiscordName);
        }

        FrameworkElement DiscordRow()
        {
            var value=UI.Text(Profile.DiscordId.Length==0?"Set up":Profile.ShareDiscord?"On":"Off",13,UI.Lilac,true);
            var row=UI.Flexible(UI.Row(UI.Space(9),UI.Glyph("\uE8F2",17,UI.Dim),UI.Space(12)),
                UI.Text("Discord presence",14),UI.Row(value,UI.Space(10),UI.Glyph("\uE76C",12,UI.Dim),UI.Space(10)));
            return UI.Button(row,"Discord presence",()=>ShowPage("discord"),Double.NaN,42);
        }

        FrameworkElement DiscordPanel()
        {
            var back=UI.Small("\uE72B","Back to Quick settings",()=>ShowPage("quick"),32);
            var heading=Heading(area.Width<360?"Discord":"Discord presence",back);
            var status=UI.Text("",12,UI.Dim);
            status.TextWrapping=TextWrapping.Wrap;
            var cup=UI.Text("\u2615",26,UI.Lilac);
            cup.TextAlignment=TextAlignment.Center;
            cup.FontFamily=new FontFamily("Segoe UI Symbol");
            var badge=UI.Box(cup,"#4B8D60DB",14);
            badge.Width=badge.Height=50;
            var title=UI.Text("",18,UI.Ink,true);
            AutomationProperties.SetName(title,"Activity preview");
            var lines=UI.Col(UI.Text("PLAYING",11,UI.Lilac,true),UI.Space(0,3),title,UI.Space(0,4),status);
            var preview=UI.Inset(area.Width<360?(FrameworkElement)lines:UI.Flexible(UI.Row(badge,UI.Space(13)),lines),19,15,true);
            var name=Search("Activity name");
            query=name;
            name.MaxLength=DiscordPresence.MaxNameLength;
            name.Text=Profile.DiscordName;
            name.SelectAll();
            var count=UI.Text("",12,UI.Dim);
            var caption=UI.Between(UI.Text("Activity name",13,UI.Ink,true),count);
            caption.Margin=new Thickness(5,13,5,8);
            var reset=UI.Small("\uE72C","Restore default activity name",delegate {
                name.Text=DiscordPresence.DefaultName;
                name.Focus();name.SelectAll();
            },32);
            var nameField=UI.Inset(UI.Flexible(UI.Space(0),name,reset),14,9);
            var input=Search("Discord Application ID");
            discordIdInput=input;
            input.MaxLength=64;
            input.Text=Profile.DiscordId;
            input.SelectAll();
            var hint=UI.Text("Paste the numeric ID",14,UI.Dim);
            hint.IsHitTestVisible=false;
            var field=UI.Inset(UI.Layer(hint,input),14,9);
            var help=UI.Text("Use your public Application ID. You can change the activity name without renaming your Discord app.",13,UI.Dim);
            help.TextWrapping=TextWrapping.Wrap;
            var portalLink=UI.Row(UI.Glyph("\uE8A7",14,UI.Lilac),UI.Space(8),UI.Text("Developer Portal",13,UI.Lilac,true));
            portalLink.HorizontalAlignment=HorizontalAlignment.Center;
            var portal=UI.Button(portalLink,"Open Discord Developer Portal",()=>Open(delegate {
                    Process.Start(new ProcessStartInfo("https://discord.com/developers/applications") { UseShellExecute=true });
                }),Double.NaN,35);
            var action=UI.Text("",14,"#201231",true);
            var off=UI.Text("Turn off",14,UI.Ink,true);
            action.TextAlignment=off.TextAlignment=TextAlignment.Center;
            Action<bool> save=enable=>{
                var id=enable?input.Text.Trim():Profile.DiscordId;
                string nextName=enable?name.Text.Trim():Profile.DiscordName;
                if(enable && (!DiscordPresence.ValidId(id) || !DiscordPresence.ValidName(nextName))) return;
                string priorId=Profile.DiscordId,priorName=Profile.DiscordName;
                bool wasOn=Profile.ShareDiscord;
                Profile.DiscordId=id;Profile.DiscordName=nextName;Profile.ShareDiscord=enable;
                try { persist(); }
                catch(Exception error) {
                    Profile.DiscordId=priorId;Profile.DiscordName=priorName;Profile.ShareDiscord=wasOn;
                    Notify(error.Message);return;
                }
                if(enable && wasOn && id==priorId && priorName!=nextName && discord!=null &&
                   DiscordState!=PresenceState.InvalidId && DiscordState!=PresenceState.Rejected)
                    discord.Rename(nextName);
                else ConfigureDiscord();
                if(enable) {input.Text=id;name.Text=nextName;}
                if(refreshPage!=null) refreshPage();
            };
            var enableButton=UI.Button(action,"Enable Discord presence",()=>save(true),Double.NaN,40,UI.Lilac,18);
            var disableButton=UI.Button(off,"Turn off Discord presence",()=>save(false),84,40,UI.Faint,18);
            var actions=UI.Flexible(UI.Space(0),enableButton,UI.Row(UI.Space(9),disableButton));
            Action refresh=delegate {
                string id=input.Text.Trim();
                string draft=name.Text.Trim();
                title.Text=draft.Length==0?"Activity name":draft;
                title.ToolTip=title.Text;
                count.Text=draft.Length+" / "+DiscordPresence.MaxNameLength;
                reset.IsEnabled=name.Text!=DiscordPresence.DefaultName;
                reset.Opacity=reset.IsEnabled?1:0.4;
                hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Hidden;
                bool valid=DiscordPresence.ValidId(id);
                bool validName=DiscordPresence.ValidName(draft);
                bool changed=id!=Profile.DiscordId || draft!=Profile.DiscordName;
                var state=DiscordState;
                switch(state) {
                    case PresenceState.Connecting:status.Text="Connecting to Discord…";break;
                    case PresenceState.Active:status.Text="Activity accepted by Discord";break;
                    case PresenceState.Confirmed:status.Text="Connected to Discord";break;
                    case PresenceState.DifferentName:status.Text="Discord returned a different name";break;
                    case PresenceState.Waiting:status.Text="Waiting for Discord Desktop";break;
                    case PresenceState.InvalidId:status.Text="Discord rejected the Application ID";break;
                    case PresenceState.Rejected:status.Text="Discord declined the activity. Retrying…";break;
                    default:status.Text=Profile.DiscordId.Length==0?"Not connected":"Off";break;
                }
                if(changed) status.Text=Profile.ShareDiscord?"Preview · Save to apply":"Preview · Not shared";
                if(!validName) status.Text="Enter an activity name.";
                else if(!valid && (id.Length!=0 || Profile.ShareDiscord)) status.Text="Enter a numeric Application ID.";
                status.Foreground=UI.Brush(!changed && (state==PresenceState.Active || state==PresenceState.Confirmed)?"#98F9D0":UI.Dim);
                bool same=Profile.ShareDiscord && !changed;
                bool retry=same && (state==PresenceState.InvalidId || state==PresenceState.Rejected || state==PresenceState.DifferentName);
                action.Text=retry?"Retry":same?"Enabled":Profile.ShareDiscord?"Save":"Enable";
                string label=retry?"Retry Discord presence":same?"Discord presence enabled":
                    Profile.ShareDiscord?"Save Discord presence":"Enable Discord presence";
                AutomationProperties.SetName(enableButton,label);
                enableButton.ToolTip=label;
                enableButton.IsEnabled=valid && validName && (!same || retry);
                disableButton.IsEnabled=Profile.ShareDiscord;
                enableButton.Opacity=enableButton.IsEnabled?1:0.62;
                disableButton.Opacity=disableButton.IsEnabled?1:0.45;
            };
            name.TextChanged+=delegate {refresh();};
            input.TextChanged+=delegate {refresh();};
            KeyEventHandler submit=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Enter && enableButton.IsEnabled) { e.Handled=true;save(true); }
            };
            input.PreviewKeyDown+=submit;
            name.PreviewKeyDown+=submit;
            refreshPage=refresh;
            refresh();
            return UI.Sheet(heading,UI.Scroll(UI.Col(preview,caption,nameField,TitleLine("Application ID",""),field,
                UI.Space(0,10),help,portal,UI.Space(0,8),actions)));
        }
    }
}
