using System;
using System.Diagnostics;
using System.Globalization;

namespace ReWindow
{
    // Use elapsed time for the countdown. Changing the system time, DST or
    // time zone must not make a focus session jump or gain extra minutes.
    internal sealed class FocusTimer
    {
        readonly Func<TimeSpan> elapsed;
        TimeSpan started, duration, finishedAt;
        public int Minutes {get;private set;}
        public TimeSpan Remaining {get;private set;}
        public bool Running {get;private set;}
        public bool Finished {get;private set;}
        public bool Paused {get {return !Finished && !Running && Remaining<TimeSpan.FromMinutes(Minutes);}}
        public bool Announcing {get {return Finished && elapsed()-finishedAt<TimeSpan.FromSeconds(30);}}
        public string Display {
            get {return TimeSpan.FromSeconds(Math.Ceiling(Remaining.TotalSeconds)).ToString(@"mm\:ss",CultureInfo.InvariantCulture);}
        }

        public FocusTimer(Func<TimeSpan> elapsed=null)
        {
            this.elapsed=elapsed??(()=>TimeSpan.FromSeconds(Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency));
            Reset(25);
        }
        public void Reset(int minutes)
        {
            Minutes=minutes;
            Running=Finished=false;
            Remaining=TimeSpan.FromMinutes(minutes);
        }
        public void Toggle()
        {
            if(Running) {
                Advance();
                Running=false;
            } else {
                if(Finished) Reset(Minutes);
                duration=Remaining;
                started=elapsed();
                Running=true;
            }
        }
        public bool Advance()
        {
            if(!Running) return false;
            var now=elapsed();
            Remaining=duration-(now-started);
            if(Remaining>TimeSpan.Zero) return false;
            Remaining=TimeSpan.Zero;
            Running=false;
            Finished=true;
            finishedAt=now;
            return true;
        }
    }
}
