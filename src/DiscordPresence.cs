using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ReWindow
{
    internal enum PresenceState { Waiting, Connecting, Active, Confirmed, DifferentName, InvalidId, Rejected, Off }

    // Discord desktop RPC over a local named pipe. Only the public application
    // ID, this process ID and the saved activity name go to Discord.
    internal sealed class DiscordPresence : IDisposable
    {
        internal const string DefaultName="Cafe with Homura";
        internal const int MaxNameLength=128;
        internal const int MaxPacket=65536;
        const int Handshake=0,Frame=1,Close=2,Ping=3,Pong=4;
        readonly TaskCompletionSource<bool> stop=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly Task worker;
        readonly string clientId,pipePrefix;
        readonly int attempts,retryMs;
        readonly string pid;
        volatile PresenceState state=PresenceState.Waiting;
        public PresenceState State {get {return state;}}

        // Each update wakes the single pipe writer, even when it's waiting
        // for a frame. A reconnect always takes the latest saved name.
        sealed class ActivityName
        {
            public readonly string Text;
            public readonly TaskCompletionSource<bool> Changed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public ActivityName(string text) {Text=text;}
        }
        volatile ActivityName requested;

        public static bool ValidName(string name)
        {
            if(String.IsNullOrWhiteSpace(name) || name.Length>MaxNameLength) return false;
            for(int i=0;i<name.Length;i++) {
                char c=name[i];
                if(Char.IsControl(c) || c=='\u2028' || c=='\u2029') return false;
                if(Char.IsSurrogate(c)) {
                    if(!Char.IsSurrogatePair(name,i)) return false;
                    i++;
                }
            }
            return true;
        }

        public void Rename(string name)
        {
            if(!ValidName(name)) throw new ArgumentException("Invalid Discord activity name.");
            var previous=requested;
            if(previous.Text==name) return;
            requested=new ActivityName(name);
            previous.Changed.TrySetResult(true);
        }

        public static bool ValidId(string id)
        {
            ulong number;
            if(String.IsNullOrEmpty(id) || id.Length<17 || id.Length>20 || id[0]=='0') return false;
            foreach(char c in id) if(c<'0' || c>'9') return false;
            return UInt64.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out number);
        }

        public DiscordPresence(string id,string name,string prefix="discord-ipc-",int attempts=10,int retryMs=10000)
        {
            if(!ValidId(id)) throw new ArgumentException("Invalid Discord Application ID.");
            if(!ValidName(name)) throw new ArgumentException("Invalid Discord activity name.");
            requested=new ActivityName(name);
            clientId=id;pipePrefix=prefix;this.attempts=attempts;this.retryMs=retryMs;
            using(var process=Process.GetCurrentProcess()) pid=process.Id.ToString(CultureInfo.InvariantCulture);
            worker=Task.Run((Func<Task>)Run);
        }

        [DataContract]
        sealed class Reply
        {
            [DataMember(Name="cmd")] public string Command {get;set;}
            [DataMember(Name="evt")] public string Event {get;set;}
            [DataMember(Name="nonce")] public string Nonce {get;set;}
            [DataMember(Name="code")] public int Code {get;set;}
            [DataMember(Name="data")] public ResponseData Data {get;set;}
        }
        [DataContract]
        sealed class ResponseData
        {
            [DataMember(Name="code")] public int Code {get;set;}
            [DataMember(Name="name")] public string Name {get;set;}
        }
        sealed class Packet { public int Op; public byte[] Body; }

        static async Task<byte[]> ReadBytes(Stream stream,int size)
        {
            var bytes=new byte[size];
            int offset=0;
            while(offset<size) {
                int read=await stream.ReadAsync(bytes,offset,size-offset).ConfigureAwait(false);
                if(read==0) throw new EndOfStreamException();
                offset+=read;
            }
            return bytes;
        }
        static async Task<Packet> ReadPacket(Stream stream)
        {
            var header=await ReadBytes(stream,8).ConfigureAwait(false);
            int length=BitConverter.ToInt32(header,4);
            if(length<0 || length>MaxPacket) throw new InvalidDataException();
            return new Packet {Op=BitConverter.ToInt32(header,0),Body=await ReadBytes(stream,length).ConfigureAwait(false)};
        }
        static Task Send(Stream stream,int op,byte[] body)
        {
            byte[] buffer=new byte[8+body.Length];
            BitConverter.GetBytes(op).CopyTo(buffer,0);
            BitConverter.GetBytes(body.Length).CopyTo(buffer,4);
            body.CopyTo(buffer,8);
            return stream.WriteAsync(buffer,0,buffer.Length);
        }
        static string JsonString(string value)
        {
            using(var output=new MemoryStream()) {
                new DataContractJsonSerializer(typeof(string)).WriteObject(output,value);
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }
        Task SetActivity(Stream stream,string nonce,string name)
        {
            string activity=name==null?"null":"{\"type\":0,\"name\":"+JsonString(name)+"}";
            string json="{\"cmd\":\"SET_ACTIVITY\",\"nonce\":\""+nonce+"\",\"args\":{\"pid\":"+pid+
                ",\"activity\":"+activity+"}}";
            return Send(stream,Frame,Encoding.UTF8.GetBytes(json));
        }

        async Task Session(NamedPipeClientStream pipe)
        {
            string nonce=null;
            bool ready=false;
            ActivityName sent=null;
            Task<Packet> read=null;
            var json=new DataContractJsonSerializer(typeof(Reply));
            using(var timeout=new Timer(delegate {pipe.Dispose();},null,8000,Timeout.Infinite)) {
                await Send(pipe,Handshake,Encoding.UTF8.GetBytes("{\"v\":1,\"client_id\":\""+clientId+"\"}")).ConfigureAwait(false);
                while(true) {
                    if(ready && sent!=requested && !stop.Task.IsCompleted) {
                        sent=requested;
                        nonce=Guid.NewGuid().ToString("N");
                        state=PresenceState.Connecting;
                        timeout.Change(8000,Timeout.Infinite);
                        await SetActivity(pipe,nonce,sent.Text).ConfigureAwait(false);
                    }
                    if(read==null) read=ReadPacket(pipe);
                    Task completed=await (sent==null?Task.WhenAny(stop.Task,read):
                        Task.WhenAny(stop.Task,read,sent.Changed.Task)).ConfigureAwait(false);
                    if(completed==stop.Task) {
                        // Closing the IPC connection is also the fallback if the
                        // client exits during an explicit clear.
                        try {
                            timeout.Change(300,Timeout.Infinite);
                            if(nonce!=null) {
                                await SetActivity(pipe,Guid.NewGuid().ToString("N"),null).ConfigureAwait(false);
                                // Leave the pipe open for Discord's clear reply.
                                // An immediate close can discard the last frame.
                                await Task.WhenAny(read,Task.Delay(220)).ConfigureAwait(false);
                            }
                        } catch(IOException) {}
                          catch(InvalidOperationException) {}
                        pipe.Dispose();
                        try {await read.ConfigureAwait(false);} catch(Exception) {}
                        return;
                    }
                    if(completed!=read) continue;
                    var packet=await read.ConfigureAwait(false);
                    read=null;
                    if(packet.Op==Ping) {await Send(pipe,Pong,packet.Body).ConfigureAwait(false);continue;}
                    if(packet.Op==Pong) continue;
                    if(packet.Op!=Frame && packet.Op!=Close) throw new InvalidDataException();
                    Reply reply;
                    using(var data=new MemoryStream(packet.Body)) reply=(Reply)json.ReadObject(data);
                    if(reply==null) throw new InvalidDataException();
                    if(packet.Op==Close) {
                        if(reply.Code==4000) state=PresenceState.InvalidId;
                        return;
                    }
                    if(reply.Nonce!=null && reply.Nonce!=nonce) continue;
                    if(reply.Event=="ERROR") {
                        state=reply.Data!=null && reply.Data.Code==4007?PresenceState.InvalidId:PresenceState.Rejected;
                        return;
                    }
                    if(!ready && reply.Event=="READY") {
                        ready=true;
                    } else if(nonce!=null && reply.Nonce==nonce && reply.Command=="SET_ACTIVITY") {
                        timeout.Change(Timeout.Infinite,Timeout.Infinite);
                        string name=reply.Data==null?null:reply.Data.Name;
                        state=String.IsNullOrEmpty(name)?PresenceState.Active:
                            name==sent.Text?PresenceState.Confirmed:PresenceState.DifferentName;
                    }
                }
            }
        }

        async Task Run()
        {
            while(!stop.Task.IsCompleted) {
                state=PresenceState.Waiting;
                for(int n=0;n<attempts && !stop.Task.IsCompleted;n++) {
                    using(var pipe=new NamedPipeClientStream(".",pipePrefix+n,PipeDirection.InOut,
                        PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)) {
                        try {pipe.Connect(20);}
                        catch(TimeoutException) {continue;}
                        catch(UnauthorizedAccessException) {continue;}
                        catch(IOException) {continue;}
                        if(stop.Task.IsCompleted) break;
                        state=PresenceState.Connecting;
                        try {await Session(pipe).ConfigureAwait(false);}
                        catch(IOException) {}
                        catch(ObjectDisposedException) {}
                        catch(InvalidDataException) {}
                        catch(SerializationException) {}
                        catch(InvalidOperationException) {}
                        break;
                    }
                }
                if(state==PresenceState.InvalidId) return;
                bool rejected=state==PresenceState.Rejected;
                if(!rejected) state=PresenceState.Waiting;
                if(!stop.Task.IsCompleted)
                    await Task.WhenAny(stop.Task,Task.Delay(rejected?Math.Max(30000,retryMs):retryMs)).ConfigureAwait(false);
            }
            state=PresenceState.Off;
        }

        public void Dispose()
        {
            stop.TrySetResult(true);
            // Never block shell restoration on a hung desktop client.
            try {worker.Wait(350);} catch(AggregateException) {}
            state=PresenceState.Off;
        }
    }
}
