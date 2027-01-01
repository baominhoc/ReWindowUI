using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        const string TestAppId="1234567890123456789";
        const string CustomName="Cà phê \"Hoa\" ☕ \\ 🎮";
        const string JsonName="Cà phê \\\"Hoa\\\" ☕ \\\\ 🎮";

        [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageTimeoutW",ExactSpelling=true)]
        static extern IntPtr QueryPresence(IntPtr dest,int message,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr response);
        static int DiscordStatus()
        {
            IntPtr h=IntPtr.Zero,response;
            while((h=FindWindowEx(IntPtr.Zero,h,null,"ReWindow"))!=IntPtr.Zero) {
                if(!Windows.IsReWindow(h)) continue;
                if(QueryPresence(h,IslandMessages.DiscordQuery,IntPtr.Zero,IntPtr.Zero,2,1000,out response)==IntPtr.Zero ||
                    response==IntPtr.Zero) break;
                var state=(PresenceState)(response.ToInt32()-1);
                Console.WriteLine("Installed Discord presence: "+state);
                return state==PresenceState.Confirmed || state==PresenceState.Active?0:1;
            }
            Console.WriteLine("No running presence reporter");
            return 2;
        }

        static void FakeFrame(Stream stream,int opcode,string json)
        {
            var payload=Encoding.UTF8.GetBytes(json);
            var packet=BitConverter.GetBytes(opcode).Concat(BitConverter.GetBytes(payload.Length)).Concat(payload).ToArray();
            stream.Write(packet,0,5);
            stream.Write(packet,5,packet.Length-5);
        }
        static string ReadActivityFrame(Stream stream,int opcode)
        {
            var read=Task.Run(delegate {
                var reader=new BinaryReader(stream,Encoding.UTF8,true);
                Require(reader.ReadInt32()==opcode,"Wrong IPC opcode");
                int bytes=reader.ReadInt32();
                Require(bytes>=0 && bytes<65536,"Wrong IPC payload size");
                return Encoding.UTF8.GetString(reader.ReadBytes(bytes));
            });
            Require(read.Wait(4000),"Timed out reading IPC packet");
            return read.Result;
        }
        static void AcceptRpc(NamedPipeServerStream server)
        {
            Require(server.WaitForConnectionAsync().Wait(4000),"No IPC connection");
            Require(ReadActivityFrame(server,0)=="{\"v\":1,\"client_id\":\""+TestAppId+"\"}","Invalid handshake");
        }

        static void DiscordTransportChecks()
        {
            // An isolated server name keeps the test completely separate from Discord.
            string prefix="rewindow-tests-"+Guid.NewGuid().ToString("N")+"-";
            using(var client=new DiscordPresence(TestAppId,DiscordPresence.DefaultName,prefix,2,80)) {
                for(int i=0;i<2;i++) {
                    using(var server=new NamedPipeServerStream(prefix+"1",PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous)) {
                        AcceptRpc(server);
                        FakeFrame(server,1,"{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{\"v\":1}}");
                        string update=ReadActivityFrame(server,1);
                        string expectedName=i==0?DiscordPresence.DefaultName:CustomName;
                        Require(update.Contains("\"cmd\":\"SET_ACTIVITY\"") && update.Contains("\"pid\":"+System.Diagnostics.Process.GetCurrentProcess().Id+",") &&
                            Regex.Unescape(update).Contains("\"activity\":{\"type\":0,\"name\":\""+expectedName+"\"}") &&
                            !update.Contains("details") && !update.Contains("state"),"Wrong Discord activity");
                        string nonce=Regex.Match(update,"\"nonce\":\"([0-9a-f]{32})\"").Groups[1].Value;
                        Require(nonce.Length==32,"Missing nonce");
                        FakeFrame(server,1,"{\"cmd\":\"SET_ACTIVITY\",\"nonce\":\"other\"}");
                        FakeFrame(server,3,"keep-alive");
                        Require(ReadActivityFrame(server,4)=="keep-alive","PING not answered");
                        Require(client.State==PresenceState.Connecting,"Activated without matching acknowledgement");
                        string details=i==0?"{\"type\":0}":"{\"type\":0,\"name\":\""+JsonName+"\"}";
                        FakeFrame(server,1,"{\"cmd\":\"SET_ACTIVITY\",\"nonce\":\""+nonce+"\",\"evt\":null,\"data\":"+details+"}");
                        var expected=i==0?PresenceState.Active:PresenceState.Confirmed;
                        Require(SpinWait.SpinUntil(()=>client.State==expected,3000),"Activity not acknowledged");
                        if(i==0) {
                            client.Rename("First edit");
                            string first=ReadActivityFrame(server,1);
                            Require(first.Contains("\"name\":\"First edit\""),"First live edit missing");
                            var oldNonce=Regex.Match(first,"\"nonce\":\"([0-9a-f]{32})\"").Groups[1].Value;
                            client.Rename(CustomName);
                            var second=ReadActivityFrame(server,1);
                            string latest=Regex.Match(second,"\"nonce\":\"([0-9a-f]{32})\"").Groups[1].Value;
                            Require(latest.Length==32 && latest!=oldNonce && second.Contains("\\\"Hoa\\\"") &&
                                Regex.Unescape(second).Contains(CustomName),"Unicode or JSON escaping failed");
                            FakeFrame(server,1,"{\"cmd\":\"SET_ACTIVITY\",\"nonce\":\""+oldNonce+"\",\"evt\":\"ERROR\"}");
                            FakeFrame(server,1,"{\"cmd\":\"SET_ACTIVITY\",\"nonce\":\""+latest+"\",\"data\":{\"name\":\""+JsonName+"\"}}");
                            Require(SpinWait.SpinUntil(()=>client.State==PresenceState.Confirmed,3000),"Live rename not confirmed");
                            server.Disconnect();
                            Require(SpinWait.SpinUntil(()=>client.State!=PresenceState.Confirmed,3000),"Stale presence after disconnect");
                        } else {
                            var close=Task.Run((Action)client.Dispose);
                            string clear=ReadActivityFrame(server,1);
                            Require(clear.Contains("\"activity\":null"),"No clear on shutdown");
                            FakeFrame(server,1,"{\"cmd\":\"SET_ACTIVITY\",\"data\":null}");
                            Require(close.Wait(2000),"Shutdown stalled");
                        }
                    }
                }
            }
            using(var server=new NamedPipeServerStream(prefix+"0",PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous))
            using(var client=new DiscordPresence(TestAppId,DiscordPresence.DefaultName,prefix,1,80)) {
                AcceptRpc(server);
                FakeFrame(server,2,"{\"code\":4000,\"message\":\"Invalid client ID\"}");
                Require(SpinWait.SpinUntil(()=>client.State==PresenceState.InvalidId,3000),"Invalid application not reported");
            }
            Console.WriteLine("Discord handshake, live rename, stale replies, Unicode, PING, reconnect, clear and rejected ID passed");
        }

        static void DiscordChecks()
        {
            DiscordTransportChecks();
            var original=Profile.Serialize();
            int saves=0;
            Profile.Parse(new[]{"discord-app-id=bad","discord-presence","discord-name=  "});
            var dock=new Dock(delegate{},new FakePlayback {Ready=true,Level=40},()=>saves++);
            try {
                Require(!Profile.ShareDiscord && Profile.DiscordId.Length==0,"Malformed ID enabled Discord");
                Require(Profile.DiscordName==DiscordPresence.DefaultName && !DiscordPresence.ValidName("\t ") &&
                    !DiscordPresence.ValidName("name\npins") && !DiscordPresence.ValidName("\uD800") &&
                    !DiscordPresence.ValidName(new string('x',129)) && DiscordPresence.ValidName(new string('x',128)),
                    "Invalid name validation or fallback");
                Require(!DiscordPresence.ValidId("12345678901234567a") &&
                    !DiscordPresence.ValidId("123") && !DiscordPresence.ValidId("99999999999999999999"),"Unsafe ID accepted");
                dock.area=new Rect(-15000,-15000,1600,900);
                dock.BuildBar();
                dock.TestPanel("quick");
                Click(Named<Button>(dock.flyout.Body,"Discord presence"));
                Require(dock.page=="discord","Discord settings not reachable");
                var body=dock.flyout.Body;
                Save(body,"discord");
                var field=Named<TextBox>(body,"Discord Application ID");
                var enable=Named<Button>(body,"Enable Discord presence");
                var disable=Named<Button>(body,"Turn off Discord presence");
                field.Text="bad";
                Require(!enable.IsEnabled && !disable.IsEnabled,"Malformed ID accepted");
                field.Text=TestAppId;
                Click(enable);
                Require(saves==1 && Profile.ShareDiscord && Profile.DiscordId==TestAppId && !enable.IsEnabled && disable.IsEnabled,"Enable failed");
                Profile.Parse(Profile.Serialize());
                Require(Profile.ShareDiscord && Profile.DiscordId==TestAppId,"Discord settings not preserved");
                var name=Named<TextBox>(body,"Activity name");
                var preview=Named<TextBlock>(body,"Activity preview");
                name.Text="   ";
                Require(!enable.IsEnabled,"Blank name accepted");
                name.Text="  "+CustomName+"  ";
                Require(preview.Text==CustomName && Profile.DiscordName==DiscordPresence.DefaultName && saves==1,
                    "Preview changed the saved name");
                Click(Named<Button>(body,"Save Discord presence"));
                Profile.Parse(Profile.Serialize());
                Require(saves==2 && Profile.ShareDiscord && Profile.DiscordId==TestAppId && Profile.DiscordName==CustomName,
                    "Saved name lost or app ID changed");
                Click(Named<Button>(body,"Restore default activity name"));
                Require(name.Text==DiscordPresence.DefaultName && Profile.DiscordName==CustomName,
                    "Reset should only change the draft");
                name.Text="Draft";
                field.Text="987654321012345678";
                dock.TestPanel("discord");
                body=dock.flyout.Body;
                name=Named<TextBox>(body,"Activity name");
                field=Named<TextBox>(body,"Discord Application ID");
                Require(name.Text=="Draft" && field.Text=="987654321012345678","Rebuilding lost edits");
                field.Text=TestAppId;
                name.Text="Góc cà phê";
                Save(body,"discord-name-preview");
                Press(name,System.Windows.Input.Key.Enter);
                Require(saves==3 && Profile.DiscordName==name.Text,"Enter did not save");
                disable=Named<Button>(body,"Turn off Discord presence");
                Click(disable);
                Profile.Parse(Profile.Serialize());
                Require(saves==4 && !Profile.ShareDiscord && Profile.DiscordId==TestAppId &&
                    Profile.DiscordName=="Góc cà phê","Turn off lost settings");
                Click(Named<Button>(body,"Restore default activity name"));
                Click(Named<Button>(body,"Enable Discord presence"));
                Require(Profile.DiscordName==DiscordPresence.DefaultName && !Profile.Serialize().Any(line=>line.StartsWith("discord-name=")),
                    "Default not restored on re-enable");
                Click(Named<Button>(body,"Back to Quick settings"));
                Require(dock.page=="quick","Back failed");
                Console.WriteLine("Discord preview, live edit, Enter, reset, resize, validation and persistence passed");
            } finally {dock.Close();Profile.Parse(original);}
        }
    }
}
