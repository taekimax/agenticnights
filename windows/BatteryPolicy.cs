using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgenticNights {
    internal enum PowerNotice { Refresh, Suspend, Resume, InteractiveResume }

    internal struct Supply {
        [StructLayout(LayoutKind.Sequential)]
        struct Status {
            public byte Line,Flags,Percent,Saver;
            public uint Remaining,Full;
        }
        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out Status value);
        internal const int Threshold=20;
        internal readonly PowerLineStatus Line;
        internal readonly int Percent;
        internal Supply(PowerLineStatus line,int percent) {
            Line=line;
            Percent=percent>=0 && percent<=100?percent:-1;
        }
        internal bool Eligible { get { return Line==PowerLineStatus.Online ||
            (Line==PowerLineStatus.Offline && Percent>=Threshold); } }
        internal bool Low { get { return Line==PowerLineStatus.Offline && Percent>=0 && Percent<Threshold; } }
        internal static Supply Read() {
            Status s;
            return GetSystemPowerStatus(out s) ? new Supply((PowerLineStatus)s.Line,s.Percent)
                : new Supply(PowerLineStatus.Unknown,-1);
        }
    }

    // A native lock request is asynchronous. Only the normal WTS / console
    // observer removes an active app lock. Never call this from diagnostic modes.
    internal static class LowBatteryLock {
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool LockWorkStation();
        internal static bool Request() { return LockWorkStation(); }
    }

    internal sealed class BatteryPolicy {
        readonly Func<long> now;
        readonly Func<bool> request;
        long retry;
        bool resumeSeen;
        internal bool Suspended { get; private set; }
        internal BatteryPolicy(Func<long> clock,Func<bool> lockPC) { now=clock; request=lockPC; }
        internal bool Handoff(Supply power,SoftLock gate,ConsoleState console) {
            if(!power.Low || !gate.Active) { retry=0; return true; }
            if(Suspended || console!=ConsoleState.Open || now()<retry) return true;
            // Throttle even if Windows accepts a request but never locks.
            retry=now()+30000;
            return request();
        }
        internal bool PowerChange(PowerNotice notice,SoftLock gate) {
            if(notice==PowerNotice.Suspend) {
                Suspended=true; resumeSeen=false; retry=0;
                return false;
            }
            if(notice==PowerNotice.Refresh) return false;
            // Windows can send automatic followed by user resume. A second
            // notification must not clear a new lock created since waking.
            if(notice==PowerNotice.InteractiveResume && resumeSeen) {
                resumeSeen=false;
                return false;
            }
            Suspended=false; retry=0;
            resumeSeen=notice==PowerNotice.Resume;
            gate.AfterSleep();
            return true;
        }
    }
}