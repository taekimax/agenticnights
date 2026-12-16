using System;
using System.IO;
using System.Text;

namespace AgenticNights {
    internal enum Phase { Preparing, Dark, Returning, Parked }
    internal sealed class Reading {
        internal string Id;
        internal byte Value, Low;
        internal Reading(string id, byte value, byte low) {
            if(String.IsNullOrEmpty(id) || value>100 || low>value)
                throw new InvalidDataException("Invalid panel reading.");
            Id=id; Value=value; Low=low;
        }
    }
    internal interface IPanel {
        Reading Read();
        void Write(string id, byte target);
        void Wait();
    }

    // Persist only brightness recovery. Read older parked records for cleanup.
    internal sealed class Ticket {
        internal Phase State;
        internal byte Prior, Low, Expected;
        internal string Id;
        internal Ticket(Reading r) {
            Id=r.Id; Prior=r.Value; Low=Expected=r.Low; State=Phase.Preparing;
        }
        private Ticket() {}
        internal static Ticket Load(string path) {
            string[] fields;
            try { fields=File.ReadAllText(path).Trim().Split(','); }
            catch(FileNotFoundException) { return null; }
            var t=new Ticket();
            if((fields.Length!=2 && fields.Length!=6) ||
               !byte.TryParse(fields[0],out t.Prior) || !byte.TryParse(fields[1],out t.Low)
               || t.Low>=t.Prior || t.Prior>100) throw new InvalidDataException();
            if(fields.Length==2) {
                // v04 had no device identity or restart intent. Recover once.
                t.Expected=t.Low; t.State=Phase.Returning;
            } else {
                if(fields[2]!="v5" || !Enum.TryParse(fields[3],false,out t.State)
                   || fields[3]!=Enum.GetName(typeof(Phase),t.State)
                   || !byte.TryParse(fields[4],out t.Expected)
                   || t.Expected<t.Low || t.Expected>100
                   || ((t.State==Phase.Dark || t.State==Phase.Preparing) && t.Expected!=t.Low))
                    throw new InvalidDataException();
                t.Id=new UTF8Encoding(false,true).GetString(Convert.FromBase64String(fields[5]));
                if(String.IsNullOrWhiteSpace(t.Id)) throw new InvalidDataException();
            }
            return t;
        }
        internal void Save(string path,Phase phase,byte expected) {
            string text=Prior+","+Low+",v5,"+phase+","+expected+","+
                Convert.ToBase64String(Encoding.UTF8.GetBytes(Id));
            string tmp=path+".new";
            using(var f=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None)) {
                byte[] bytes=Encoding.UTF8.GetBytes(text);
                f.Write(bytes,0,bytes.Length); f.Flush(true);
            }
            if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
            State=phase; Expected=expected;
        }
    }

    // Called by one serial worker. No panel I/O on the Windows message pump.
    internal sealed class Workflow {
        readonly string marker;
        readonly IPanel panel;
        readonly Func<long> clock;
        readonly Func<ConsoleState> console;
        long lastActivity, earliestToggle;
        bool ending, loaded, retryReturn, parkedReady, resumeRequested;
        ConsoleState last=ConsoleState.Unknown;
        Ticket ticket;
        internal bool PanelAllowed, Automatic, Listening;
        internal Func<bool> StopDimming=delegate { return false; };
        internal int Minutes;
        internal string Error="";
        internal string State { get { return ticket==null ? "Idle" : ticket.State.ToString(); } }
        internal Workflow(string home,IPanel panel,Func<long> milliseconds,Func<ConsoleState> console) {
            marker=Path.Combine(home,"brightness-restore.txt");
            this.panel=panel; clock=milliseconds; this.console=console;
            lastActivity=clock();
        }
        void Load() {
            if(loaded) return;
            ticket=Ticket.Load(marker);
            retryReturn=ticket!=null; // a previous process cannot own a current lock
            loaded=true;
        }
        void Clear() {
            File.Delete(marker);
            ticket=null; retryReturn=false; parkedReady=false;
            lastActivity=clock();
        }
        Reading Check() {
            Reading r=panel.Read();
            if(r==null) throw new InvalidOperationException("Waiting for original panel.");
            if(ticket.Id==null) ticket.Id=r.Id;
            if(!String.Equals(ticket.Id,r.Id,StringComparison.OrdinalIgnoreCase) || ticket.Low!=r.Low)
                throw new InvalidOperationException("Panel identity or range changed.");
            return r;
        }
        void Change(byte target) {
            // Some drivers apply a write and still report an error. Read back
            // before retrying, including after a failed method invocation.
            try { panel.Write(ticket.Id,target); } catch(Exception) { }
            Reading seen=null;
            for(int i=0;i<20;i++) {
                if(i!=0) panel.Wait();
                try { seen=Check(); }
                catch(Exception) { if(i==19) throw; continue; }
                if(seen.Value==target) return;
            }
            // A partial write must not be mistaken for a later manual edit.
            if(seen.Value!=ticket.Expected)
                ticket.Save(marker,ticket.State==Phase.Preparing ? Phase.Returning : ticket.State,seen.Value);
            throw new IOException("Brightness not confirmed.");
        }
        void Dim() {
            lastActivity=clock();
            if(!PanelAllowed || StopDimming() || ending || !Listening || console()!=ConsoleState.Open) return;
            Reading r=panel.Read();
            // A desktop or closed-lid dock can have only external displays.
            if(r==null || ticket!=null || r.Value==r.Low) return;
            var next=new Ticket(r);
            next.Save(marker,Phase.Preparing,r.Low);
            ticket=next; parkedReady=false;
            try {
                if(StopDimming() || console()!=ConsoleState.Open) { Clear(); return; }
                Change(r.Low);
                ticket.Save(marker,Phase.Dark,r.Low);
            } catch {
                if(ticket!=null) Return(false);
                throw;
            }
        }
        void Return(bool park) {
            if(ticket==null) return;
            if(!park) retryReturn=true;
            Phase desired=park?Phase.Parked:Phase.Returning;
            // Persist resume intent even if WMI disappears before the first read.
            if(ticket.Id!=null && ticket.State!=desired) ticket.Save(marker,desired,ticket.Expected);
            Reading r=Check();
            if(r.Value!=ticket.Expected && r.Value!=ticket.Prior && r.Value!=ticket.Low) {
                Clear(); return; // a newer setting belongs to Windows or the user
            }
            if(ticket.State!=desired) ticket.Save(marker,desired,ticket.Expected);
            if(r.Value!=ticket.Prior) Change(ticket.Prior);
            if(park) {
                if(ticket.Expected!=ticket.Prior) ticket.Save(marker,Phase.Parked,ticket.Prior);
                parkedReady=true;
            } else Clear();
        }
        internal void Activity() {
            lastActivity=clock();
            if(ending) return;
            Load();
            if(ticket!=null) {
                earliestToggle=clock()+2500;
                Return(false);
            }
        }
        internal void Cover(CoverMode mode) {
            // The cover itself also works on desktops with no WMI panel.
            if(mode==CoverMode.Black || mode==CoverMode.Dimmed) Manual(false);
            else Activity();
        }
        internal void Manual(bool toggle) {
            if(ending) return;
            Load();
            if(ticket!=null) {
                if(toggle) Activity();
                return;
            }
            if(!toggle || clock()>=earliestToggle) Dim();
        }
        internal void BeginEnd() {
            ending=true; Load();
            Return(false);
        }
        internal void CancelEnd() {
            ending=false; lastActivity=clock();
            Tick();
        }
        internal void ResetIdle() { lastActivity=clock(); }
        internal void Session(bool locked) {
            if(ending) return;
            ConsoleState actual=console();
            if(actual==ConsoleState.Away) return;
            if(!locked) resumeRequested=true;
            // A fast lock/unlock can complete before its first event is handled.
            if(locked && actual==ConsoleState.Open) resumeRequested=true;
            if(locked && actual==ConsoleState.Unknown) {
                Load(); last=ConsoleState.Locked;
                if(ticket!=null && ticket.State==Phase.Dark) Return(true);
                return;
            }
            Tick();
        }
        internal void Tick() {
            if(ending) return;
            Load();
            ConsoleState now=console();
            bool unlock=now==ConsoleState.Open && (last==ConsoleState.Locked || resumeRequested);
            if(now!=ConsoleState.Unknown && now!=ConsoleState.Away) last=now;
            if(unlock) {
                resumeRequested=false;
                Activity(); return;
            }
            if(now!=ConsoleState.Open) ResetIdle();
            if(ticket!=null) {
                if(retryReturn || ticket.State==Phase.Preparing || ticket.State==Phase.Returning || !PanelAllowed) {
                    Return(false); return;
                }
                if(now==ConsoleState.Locked && ticket.State==Phase.Dark) {
                    Return(true); return;
                }
                if(ticket.State==Phase.Parked) {
                    if(!parkedReady) Return(true);
                    if(ticket!=null && now==ConsoleState.Open) Return(false);
                    return;
                }
                if(Check().Value!=ticket.Low) Clear();
                return;
            }
            if(now==ConsoleState.Open && PanelAllowed && Automatic && Listening &&
               clock()-lastActivity>=Preferences.DelayMs(Minutes)) Dim();
        }
    }
}