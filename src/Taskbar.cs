using System;
using System.Collections.Generic;

namespace ReWindow
{
    // All calls are made by the dock dispatcher. Keep ownership separate from
    // the user's preference so a failed startup never hides the taskbar.
    internal sealed class Taskbar
    {
        readonly HashSet<IntPtr> hidden=new HashSet<IntPtr>();

        public void Sync(bool hide)
        {
            if(!hide && hidden.Count==0) return;
            Sync(hide,Windows.Taskbars(),Windows.TaskbarVisible,Windows.SetTaskbarVisible);
        }

        internal void Sync(bool hide,IEnumerable<IntPtr> current,Func<IntPtr,bool> visible,Func<IntPtr,bool,bool> set)
        {
            var live=new HashSet<IntPtr>(current);
            // During a display change Explorer may briefly expose no shell
            // handle. Do not forget a taskbar we must restore on the next tick.
            if(live.Count==0) return;
            hidden.IntersectWith(live);
            foreach(var h in live) {
                if(hide) {
                    if(visible(h) && set(h,false)) hidden.Add(h);
                } else if(hidden.Contains(h)) {
                    // A previous asynchronous hide may still be queued. Send the
                    // matching show even if the visibility flag hasn't changed.
                    if(set(h,true)) hidden.Remove(h);
                }
            }
        }

        // Explicit recovery after a forced process termination, when there is
        // no live instance to remember which handles it hid.
        public static void RestoreAll()
        {
            foreach(var h in Windows.Taskbars()) Windows.SetTaskbarVisible(h,true);
        }
    }
}
