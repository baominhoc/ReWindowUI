using System;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Threading;

namespace ReWindow
{
    // NetworkInterface.GetIsNetworkAvailable can take tens of milliseconds.
    // Query off the UI thread once and let Windows signal subsequent changes.
    internal sealed class NetworkStatus : IDisposable
    {
        readonly Dispatcher dispatcher;
        readonly Action<bool> update;
        volatile bool disposed;
        int revision;

        public NetworkStatus(Dispatcher dispatcher,Action<bool> update)
        {
            this.dispatcher=dispatcher;
            this.update=update;
        }
        public void Start()
        {
            ThreadPool.QueueUserWorkItem(delegate {
                if(disposed) return;
                try {
                    NetworkChange.NetworkAvailabilityChanged+=Changed;
                    if(disposed) { NetworkChange.NetworkAvailabilityChanged-=Changed;return; }
                    int version=Volatile.Read(ref revision);
                    Publish(version,NetworkInterface.GetIsNetworkAvailable());
                } catch(NetworkInformationException) { Publish(0,false); }
                  catch(PlatformNotSupportedException) { Publish(0,false); }
            });
        }
        void Changed(object sender,NetworkAvailabilityEventArgs e)
        {
            Publish(Interlocked.Increment(ref revision),e.IsAvailable);
        }
        void Publish(int version,bool online)
        {
            if(disposed || dispatcher.HasShutdownStarted) return;
            dispatcher.BeginInvoke(new Action(delegate {
                if(!disposed && version==Volatile.Read(ref revision)) update(online);
            }),DispatcherPriority.Background);
        }
        public void Dispose()
        {
            disposed=true;
            NetworkChange.NetworkAvailabilityChanged-=Changed;
        }
    }
}
