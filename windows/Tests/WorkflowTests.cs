using System;
using System.IO;
using System.Diagnostics;

namespace AgenticNights {
    // Runs before the live mutex, tray, power request or WMI provider is created.
    internal sealed class WorkflowTests {
        const string Prefix="AgenticNights-v10-test-";
        sealed class Fake : IPanel {
            internal byte Level=73, Minimum=0;
            internal string Id="test-panel";
            internal int Reads, Writes, FailReads, DropWrites, ThrowAfterWrite, Partial, ReadLag;
            internal byte? Pending;
            internal bool Disconnected;
            public Reading Read() {
                Reads++;
                if(Disconnected) return null;
                if(FailReads>0) { FailReads--; throw new IOException("provider unavailable"); }
                if(Pending.HasValue && ReadLag--<=0) { Level=Pending.Value; Pending=null; }
                return new Reading(Id,Level,Minimum);
            }
            public void Write(string id,byte target) {
                if(id!=Id) throw new Exception("wrong panel");
                Writes++;
                if(DropWrites>0) { DropWrites--; return; }
                if(Partial>0) { Level=(byte)Partial; Partial=0; return; }
                if(ReadLag>0) Pending=target; else Level=target;
                if(ThrowAfterWrite>0) { ThrowAfterWrite--; throw new IOException("applied before error"); }
            }
            public void Wait() {}
        }
        string home,path;
        long time;
        ConsoleState console;
        Fake p;
        Workflow w;
        int count;
        void Start() {
            w=new Workflow(home,p,delegate {return time;},delegate {return console;})
                { PanelAllowed=true,Minutes=15,Automatic=true,Listening=true };
        }
        void Fresh() {
            File.Delete(path); File.Delete(path+".new");
            p=new Fake(); console=ConsoleState.Open; time=0; Start();
        }
        void Check(bool ok,string name) {
            if(!ok) throw new Exception("FAIL "+name+" "+w.State+" level="+p.Level+" writes="+p.Writes);
            Console.WriteLine("PASS "+name); count++;
        }
        static bool Fails(Action action) {
            try { action(); return false; } catch(IOException) { return true; }
            catch(InvalidDataException) { return true; } catch(InvalidOperationException) { return true; }
        }
        bool Clear { get { return !File.Exists(path) && w.State=="Idle"; } }
        void Input(bool local,bool device,bool hardware,uint kind) {
            if(WindowsInput.Accept(local,device,hardware,kind,true)) w.Activity();
        }
        void Scenarios() {
            Fresh();
            time=899999; w.Tick();
            Check(Clear && p.Writes==0 && p.Reads==0,"no work before idle threshold");
            Input(false,true,true,1); Input(true,false,false,0);
            time++; w.Tick();
            Check(p.Level==0 && p.Writes==1 && Ticket.Load(path).Prior==73,"remote and synthetic activity do not defeat AC idle dim");
            Input(false,true,true,0); Input(true,true,false,1); Input(true,false,true,2);
            console=ConsoleState.Away; w.Session(false); w.Tick(); console=ConsoleState.Open; w.Tick();
            Check(w.State=="Dark" && p.Writes==1 && p.Level==0,"remote unlock, anonymous and virtual input leave panel dark");
            Input(true,true,true,1); w.Manual(true); w.Session(false); w.Activity(); w.Tick();
            Check(Clear && p.Level==73 && p.Writes==2,"local keyboard restores once, toggle and unlock cannot bounce");
            time+=899999; w.Tick();
            Check(Clear && p.Writes==2,"fresh idle deadline after restore");
            time++; w.Tick(); Input(true,true,true,0);
            Check(Clear && p.Level==73 && p.Writes==4,"mouse resume on second cycle");
            w.Manual(false); Input(true,true,true,2);
            Check(Clear && p.Writes==6 && p.Level==73,"device-backed touchpad resume");
            Check(!WindowsInput.Accept(true,true,true,2,false) &&
                  !WindowsInput.OnHardwareBus(@"ROOT\RDP_KBD") &&
                  !WindowsInput.OnHardwareBus(@"SWD\Virtual") &&
                  WindowsInput.OnHardwareBus(@"ACPI\Keyboard") &&
                  WindowsInput.OnHardwareBus(@"USB\Device"),"input bus and touchpad gates");
            Fresh(); w.Manual(false); w.Manual(false); w.Tick();
            Check(p.Writes==1 && Ticket.Load(path).Prior==73,"duplicate dim preserves original snapshot");
            console=ConsoleState.Locked; w.Session(true); w.Tick(); w.Session(true);
            Check(w.State=="Parked" && p.Writes==2 && p.Level==73,"native lock lights sign-in exactly once");
            time+=1000000; w.Tick(); console=ConsoleState.Open; w.Session(false);
            Check(Clear && p.Writes==2 && p.Level==73,"unlock clears parked intent without writing twice");
            Fresh(); w.Manual(false); w.Session(false);
            Check(Clear && p.Level==73 && p.Writes==2,"unlock without lock notification recovers");
            Fresh(); w.Manual(false); console=ConsoleState.Locked; w.Tick();
            console=ConsoleState.Open; w.Tick();
            Check(Clear && p.Level==73 && p.Writes==2,"missed notifications recovered by console polling");
            Fresh(); w.Manual(false); console=ConsoleState.Unknown; w.Session(false);
            console=ConsoleState.Open; w.Tick();
            Check(Clear && p.Writes==2,"transient WTS failure during unlock");
            Fresh(); w.Manual(false); console=ConsoleState.Locked; p.DropWrites=1;
            bool failed=Fails(w.Tick); console=ConsoleState.Open; w.Session(false);
            Check(failed && Clear && p.Level==73 && p.Writes==3,"failed sign-in lighting retried on unlock");
            Fresh(); w.Manual(false); p.Level=49; w.Activity();
            Check(Clear && p.Writes==1 && p.Level==49,"manual brightness wins");
            Fresh(); File.WriteAllText(path,"100,0"); p.Level=100; w.Tick();
            Check(Clear && p.Writes==0,"observed stale v04 marker retired without a write");
            Fresh(); File.WriteAllText(path,"87,0"); p.Level=0; w.Tick(); w.Tick();
            Check(Clear && p.Level==87 && p.Writes==1,"legacy recovery exactly once");
            Fresh(); File.WriteAllText(path,"255,0"); bool invalid=Fails(w.Tick);
            Check(invalid && File.Exists(path) && p.Writes==0,"malformed state preserved and rejected");
            Fresh(); File.WriteAllText(path+".new","87,"); w.Tick();
            Check(Clear && p.Writes==0,"interrupted temp file ignored");
            Fresh(); w.Manual(false); p.Id="new-panel"; bool wrong=Fails(w.Activity);
            Check(wrong && File.Exists(path) && p.Writes==1,"different panel cannot receive stale value");
            p.Id="test-panel"; w.Tick();
            Check(Clear && p.Level==73,"matching panel returns");
            Fresh(); p.Level=0; w.Manual(false); w.Activity();
            Check(Clear && p.Writes==0,"user already at minimum");
            Fresh(); p.Minimum=5; w.Manual(false); p.ReadLag=5; w.Activity();
            Check(Clear && p.Writes==2 && p.Level==73,"nonzero minimum and delayed confirmation");
            Fresh(); w.Manual(false); p.ThrowAfterWrite=1; w.Activity();
            Check(Clear && p.Writes==2 && p.Level==73,"post-write exception verified before retry");
            Fresh(); w.Manual(false); p.FailReads=1; bool retry=Fails(w.Activity); w.Tick();
            Check(retry && Clear && p.Level==73 && p.Writes==2,"transient read failure retried");
            Fresh(); w.Manual(false); p.FailReads=1; Fails(w.Activity); Start(); w.Tick();
            Check(Clear && p.Level==73 && p.Writes==2,"pending resume survives read outage and restart");
            Fresh(); w.Manual(false); p.Partial=32; bool partial=Fails(w.Activity);
            Check(partial && Ticket.Load(path).Expected==32 && p.Level==32,"partial return stays pending");
            Start(); w.Tick(); w.Tick();
            Check(Clear && p.Writes==3 && p.Level==73,"return resumes after process restart");
            Fresh(); w.Manual(false); p.Partial=22; Fails(w.Activity); p.Level=68; w.Tick();
            Check(Clear && p.Writes==2 && p.Level==68,"user edit after partial return wins");
            Fresh(); p.Partial=19; bool rollback=Fails(delegate {w.Manual(false);});
            Check(rollback && Clear && p.Writes==2 && p.Level==73,"failed dim rolls back partial change");
            Fresh(); var t=new Ticket(p.Read()); t.Save(path,Phase.Preparing,0); p.Level=0; w.Tick();
            Check(Clear && p.Level==73 && p.Writes==1,"interrupted dim transaction recovered");
            Fresh(); w.Manual(false); w.PanelAllowed=false; w.Tick(); w.Manual(false);
            Check(Clear && p.Level==73 && p.Writes==2,"panel disallowed restores and blocks new dim");
            Fresh(); w.Listening=false; time+=1000000; w.Tick(); w.Manual(false);
            Check(Clear && p.Writes==0,"input registration failure disables dim");
            Fresh(); console=ConsoleState.Unknown; time+=1000000; w.Tick(); w.Manual(false);
            Check(Clear && p.Writes==0,"unknown console blocks dim");
            Fresh(); w.Manual(false); Start(); w.Tick();
            Check(Clear && p.Level==73 && p.Writes==2,"app restart recovers brightness and starts unlocked");
            Fresh(); w.Manual(false); w.BeginEnd(); w.Activity(); w.Tick();
            Check(Clear && p.Writes==2 && p.Level==73,"session end restores for sign-in and clears intent");
            Start(); w.Tick(); time+=16000; w.Tick();
            Check(Clear && p.Writes==2,"restart does not re-arm");
            Fresh(); w.Manual(false); w.BeginEnd(); w.CancelEnd(); time+=16000; w.Tick();
            Check(Clear && p.Level==73 && p.Writes==2,"cancelled shutdown resumes normal idle deadline");
            Fresh(); w.Manual(false); console=ConsoleState.Locked; w.Tick(); Start(); w.Tick();
            time+=1000000; w.Tick(); console=ConsoleState.Open; w.Session(false);
            Check(Clear && p.Level==73 && p.Writes==2,"old parked record cleared without re-arming");
            Fresh(); w.Manual(false); Start(); p.Level=64; w.Tick(); time+=16000; w.Tick();
            Check(Clear && p.Level==64 && p.Writes==1,"startup respects manually changed level");
            Fresh(); w.Automatic=false; time+=1000000; w.Tick();
            Check(Clear && p.Writes==0,"auto-dim preference respected");
        }
        void SoftLockChecks() {
            Fresh();
            int changes=0;
            CoverMode current=CoverMode.Open;
            using(var gate=new SoftLock(delegate { return time; },delegate(CoverMode m) {
                changes++; current=m;
                w.Cover(m);
            })) {
                gate.IdleOption(true); gate.Arm(true);
                Check(!gate.Configured && !gate.Active && !gate.OnIdle,"app lock is opt-in");
                Check(!gate.Setup("012","012") && !gate.Setup("text","text") &&
                    !gate.Setup("0001","0002") && !gate.Setup("1234567890123","1234567890123"),
                    "reject invalid and mismatched app codes");
                Check(gate.Setup("0001","0001") && gate.Configured && !gate.Active,"app code configured");
                gate.Arm(false);
                Check(!gate.Active,"cannot arm without local input and open console");
                w.Manual(false); gate.Arm(true);
                Check(current==CoverMode.Black && changes==1 && p.Writes==1 && p.Level==0,
                    "manual app lock covers without duplicating an existing dim");
                if(WindowsInput.Accept(false,true,true,1,true)) gate.Local();
                if(WindowsInput.Accept(true,false,false,0,true)) gate.Local();
                Check(current==CoverMode.Black && changes==1,"remote or anonymous input keeps prompt hidden");
                Check(!gate.Setup("3333","3333") && !gate.Submit("0001"),"no code change or unlock from black state");
                gate.Local(); gate.Local();
                Check(current==CoverMode.Prompt && changes==2 && Clear && p.Level==73 && p.Writes==2,"local activity restores once behind code prompt");
                Check(!gate.Submit("0002") && !gate.Submit("") && gate.Active,"wrong or blank code leaves covers up");
                time+=19999; gate.Tick(true,15);
                Check(current==CoverMode.Prompt,"no early prompt timeout");
                time++; gate.Tick(true,15);
                Check(current==CoverMode.Black && gate.Active && p.Level==0 && p.Writes==3,"timeout re-dims while locked");
                gate.Local(); gate.Back();
                Check(current==CoverMode.Black,"cancel returns to black, still locked");
                gate.Local();
                Check(gate.Submit("0001") && !gate.Active && current==CoverMode.Open,"valid app code unlocks");
                Check(!gate.Submit("0001") && p.Writes==6 && p.Level==73 && Clear,"repeated submit cannot duplicate restore");
                gate.IdleOption(true); time+=900000; gate.Tick(false,15);
                Check(!gate.Active,"no idle locking on low battery or inactive console");
                time+=899999; gate.Tick(true,15);
                Check(!gate.Active,"idle threshold based on eligible time");
                time++; gate.Tick(true,15);
                Check(current==CoverMode.Black,"idle option covers after delay");
                gate.Local(); gate.Abort();
                Check(!gate.Active && !gate.OnIdle,"display failure releases lock and disables automatic lock");
                gate.Dispose();
                Check(!gate.Active && !gate.Configured && !gate.OnIdle,"dispose clears in-memory verifier and active state");
            }
        }
        void PowerChecks() {
            Fresh();
            string setting=Path.Combine(home,"allow-display-sleep");
            Check(Preferences.KeepDisplays(setting),"default keeps all displays active");
            Check(Preferences.SaveDisplayPower(setting,false) && !Preferences.KeepDisplays(setting),
                "Windows display timeout preference persists");
            Check(Preferences.SaveDisplayPower(setting,true) && Preferences.KeepDisplays(setting),
                "active displays preference persists");
            string calls="";
            bool fail=false;
            var power=new PowerState(delegate(int kind,bool on) {
                if(fail && kind==0) throw new IOException();
                calls+=(kind==0?"D":"S")+(on?"+":"-");
            });
            power.Apply(false,true,ConsoleState.Open);
            power.Apply(true,true,ConsoleState.Open);
            power.Apply(true,true,ConsoleState.Open);
            Check(calls=="S+D+" && power.SystemOn && power.DisplayOn,"AC requests system then display exactly once");
            power.Apply(true,false,ConsoleState.Open);
            Check(calls=="S+D+D-" && power.SystemOn && !power.DisplayOn,"allowing display sleep keeps PC awake");
            power.Apply(true,true,ConsoleState.Open);
            power.Apply(true,true,ConsoleState.Locked);
            power.Apply(true,true,ConsoleState.Away);
            power.Apply(true,true,ConsoleState.Unknown);
            Check(calls=="S+D+D-D+D-" && !power.DisplayOn,"native lock or switch releases display request");
            power.Apply(true,true,ConsoleState.Open);
            power.Apply(false,true,ConsoleState.Open);
            power.Apply(false,false,ConsoleState.Open);
            Check(calls=="S+D+D-D+D-D+D-S-" && !power.SystemOn && !power.DisplayOn,"unlock reacquires and low battery or exit clears both once");
            fail=true;
            Check(Fails(delegate {power.Apply(true,true,ConsoleState.Open);}) && power.SystemOn && !power.DisplayOn,
                  "display error preserves system request");
            fail=false; power.Apply(true,true,ConsoleState.Open); fail=true;
            Check(Fails(delegate {power.Apply(false,false,ConsoleState.Open);}) && !power.SystemOn && power.DisplayOn,
                  "failed display release still clears system request");
            fail=false; power.Apply(false,false,ConsoleState.Open);
            Check(!power.DisplayOn && !power.SystemOn,"failed display release retries");
        }
        void DisplayChecks() {
            Fresh();
            w.Automatic=false;
            int changes=0;
            using(var gate=new SoftLock(delegate { return time; },delegate(CoverMode mode) {
                changes++;
                w.Cover(mode);
            })) {
                gate.Blackout(false,true);
                time=300000; gate.Tick(false,5,true);
                Check(!gate.Covered && p.Writes==0,"ineligible blackout ignored");
                time+=299999; gate.Tick(true,5,true);
                Check(!gate.Covered && p.Writes==0,"all-display idle deadline respects five minute floor");
                time++; gate.Tick(true,5,true);
                Check(gate.Dimmed && gate.Covered && !gate.Active && !gate.Configured && p.Level==0,
                    "idle blackout without any app code");
                gate.ObserveSession(ConsoleState.Away,false);
                if(WindowsInput.Accept(true,false,false,0,true)) gate.Local();
                gate.Tick(true,5,true); w.Cover(gate.Mode);
                Check(changes==1 && p.Writes==1 && gate.Dimmed,"remote input and a layout rebuild preserve original dim");
                if(WindowsInput.Accept(true,true,true,2,true)) gate.Local();
                gate.Blackout(true,true); w.Tick();
                Check(!gate.Covered && p.Level==73 && p.Writes==2 && Clear,"trackpad clears all covers and toggle cannot bounce");
                time+=3000; gate.Blackout(true,true); gate.Blackout(true,true);
                Check(!gate.Covered && p.Level==73 && p.Writes==4 && Clear,"tray or hotkey toggles blackout and restores once");
                p.Disconnected=true;
                gate.Blackout(true,false);
                Check(gate.Dimmed && Clear && p.Writes==4,"external-only blackout requires no brightness provider");
                gate.Local();
                Check(!gate.Covered && Clear && p.Writes==4,"external-only restore needs no recovery file");
                p.Disconnected=false; p.Level=0;
                gate.Blackout(true,false);
                gate.ObserveSession(ConsoleState.Locked,true);
                Check(!gate.Covered && Clear && p.Level==0 && p.Writes==4,"native handoff clears covers even at original minimum");
                gate.ObserveSession(ConsoleState.Open,false);
                p.Level=84; gate.Blackout(true,false);
                p.Disconnected=true;
                bool failed=Fails(gate.Local);
                Check(failed && !gate.Covered && !Clear,"undocking cannot strand covers while waiting for panel");
                p.Disconnected=false; w.Tick(); w.Tick();
                Check(Clear && p.Level==84 && p.Writes==6,"reconnected panel restored exactly once");
                gate.Blackout(true,false);
                gate.ObserveSession(ConsoleState.Open,true); gate.ObserveSession(ConsoleState.Open,false);
                Check(!gate.Covered && Clear && p.Writes==8,"fast Hello clears passive blackout");
                gate.Setup("0478","0478"); gate.IdleOption(true);
                time+=300000; gate.Tick(true,5,true);
                Check(gate.Mode==CoverMode.Black && gate.Active && !gate.Dimmed,"app lock wins over ordinary blackout on idle");
                gate.Blackout(true,true);
                Check(gate.Mode==CoverMode.Prompt && gate.Active && p.Level==84,"toggle shows prompt without dismissing app lock");
                gate.Submit("0478"); gate.IdleOption(false);
                time+=300000; gate.Tick(true,5,true);
                Check(gate.Dimmed && !gate.Active,"switching idle lock off resumes passive blackout");
                gate.Local();
            }
        }
        void NativeHandoffChecks() {
            Fresh();
            int opens=0;
            var queue=new System.Collections.Generic.Queue<Action>();
            using(var gate=new SoftLock(delegate {return time;},delegate(CoverMode mode) {
                if(mode==CoverMode.Open) opens++;
                queue.Enqueue(delegate { w.Cover(mode); });
            })) {
                Action drain=delegate { while(queue.Count!=0) queue.Dequeue()(); };
                Action<bool> notify=delegate(bool locked) {
                    gate.ObserveSession(console,locked);
                    if(!gate.Active && console!=ConsoleState.Away)
                        queue.Enqueue(delegate {w.Session(locked);});
                    drain();
                };
                Action poll=delegate {
                    gate.ObserveSession(console,null);
                    gate.Tick(console==ConsoleState.Open,5);
                    w.Automatic=!gate.OnIdle && !gate.Active;
                    drain(); w.Tick();
                };
                gate.Setup("0512","0512"); gate.IdleOption(true);
                gate.Arm(true); drain();
                Check(gate.Mode==CoverMode.Black && p.Level==0,"app covered before native lock");
                console=ConsoleState.Away; notify(true); notify(false); poll();
                console=ConsoleState.Open; notify(false);
                Check(gate.Active && opens==0 && p.Level==0,"remote events and lone unlock do not dismiss app cover");
                console=ConsoleState.Locked; notify(true); notify(true); poll();
                Check(!gate.Active && gate.Configured && gate.OnIdle && opens==1 && p.Writes==2 &&
                    p.Level==73 && Clear,"native lock clears black cover and restores once, preserving preferences");
                time+=900000; poll(); gate.Arm(true); drain();
                Check(!gate.Active && p.Writes==2,"no manual or idle re-lock on sign-in screen");
                console=ConsoleState.Open; notify(false); poll();
                Check(!gate.Active && p.Writes==2,"Windows sign-in returns directly to the desktop");
                time+=299999; poll();
                Check(!gate.Active,"full fresh idle interval after native unlock");
                time++; poll();
                Check(gate.Mode==CoverMode.Black && p.Level==0,"app idle lock re-arms at configured delay");
                gate.Local(); drain(); int before=p.Writes;
                console=ConsoleState.Locked; notify(true); console=ConsoleState.Open; notify(false);
                Check(!gate.Active && opens==2 && p.Level==73 && p.Writes==before,"Windows lock dismisses visible prompt without a second brightness write");
                gate.Arm(true); drain(); console=ConsoleState.Locked; poll();
                Check(!gate.Active && Clear && p.Level==73 && opens==3,"polling alone detects lock and restores");
                time+=600000; console=ConsoleState.Open; poll();
                Check(!gate.Active && p.Level==73,"missed unlock notification resets timer on open console");
                gate.Arm(true); drain(); console=ConsoleState.Unknown; notify(true); poll();
                Check(gate.Active && p.Level==0,"unconfirmed session status keeps the cover");
                console=ConsoleState.Locked; poll(); console=ConsoleState.Open; notify(false);
                Check(!gate.Active && p.Level==73 && opens==4,"lock confirmed after temporary WTS outage");
                gate.Arm(true); drain(); notify(true);
                Check(gate.Active && p.Level==0,"lock message alone while console open waits for confirmation");
                notify(false);
                Check(!gate.Active && opens==5 && p.Level==73,"fast local lock and Hello pair completes between polls");
                gate.Arm(true); drain(); notify(true); time+=5001; notify(false);
                Check(gate.Active && p.Level==0,"expired lock event cannot clear a later cover");
                notify(true); console=ConsoleState.Away; poll(); console=ConsoleState.Open; notify(false);
                Check(gate.Active && p.Level==0,"console disconnect breaks unfinished lock and unlock pair");
                p.DropWrites=1; console=ConsoleState.Locked;
                bool failed=Fails(delegate {notify(true);});
                Check(failed && !gate.Active && p.Level==0 && File.Exists(path),"provider failure leaves pending recovery with covers removed");
                drain(); poll(); console=ConsoleState.Open; notify(false);
                Check(Clear && p.Level==73 && !gate.Active && opens==6,"pending brightness retries before or on sign-in");
                gate.Arm(true); drain(); p.Level=62; console=ConsoleState.Locked; notify(true);
                Check(!gate.Active && Clear && p.Level==62,"native handoff respects external brightness change");
                console=ConsoleState.Open; notify(false); gate.Arm(true); drain(); gate.Local(); drain();
                Check(gate.Submit("0512") && gate.OnIdle,"saved code still works on a later manual app lock");
                drain();
            }
        }
        SoftLock Persistent() {
            return new SoftLock(delegate{return time;},delegate{},home);
        }
        void PreferenceChecks() {
            Fresh();
            var delay=Path.Combine(home,"idle-minutes.txt");
            Check(Preferences.ReadDelay(delay)==15,"missing idle delay defaults to 15 minutes");
            File.WriteAllText(delay,"1");
            Check(Preferences.ReadDelay(delay)==5 && Preferences.DelayMs(0)==300000L,"legacy short delays clamped to five minutes");
            File.WriteAllText(delay,"bad");
            Check(Preferences.ReadDelay(delay)==15 && Preferences.DelayMs(1441)==900000L,"bad delays use default");
            Check(Preferences.WriteDelay(delay,1) && File.ReadAllText(delay)=="5","saved minimum is five minutes");
            Check(Preferences.WriteDelay(delay,10) && Preferences.ReadDelay(delay)==10,"longer preference round trip");
            w.Minutes=1; time=299999; w.Tick();
            Check(Clear && p.Writes==0,"auto dim blocked at 4 min 59.999 sec");
            time++; w.Tick();
            Check(p.Level==0 && p.Writes==1,"auto dim allowed at exactly five minutes");
            w.Activity(); w.Manual(false);
            Check(p.Level==0,"manual dim remains immediate");
            w.Activity();
            string settings=Path.Combine(home,Preferences.CodeFile);
            using(var gate=Persistent()) {
                Check(!gate.Configured && !gate.Active && !gate.OnIdle && !gate.StorageError,"clean profile starts unlocked");
                Check(gate.Setup("0714","0714") && gate.IdleOption(true),"persist code and idle option");
                gate.Arm(true);
                Check(gate.Active && !gate.Setup("6200","6200") && !gate.IdleOption(false),"locked app rejects reset or preference changes");
            }
            time+=900000;
            using(var gate=Persistent()) {
                Check(!gate.Active && gate.Configured && gate.OnIdle,"reopen unlocked with saved verifier and preference");
                time+=299999; gate.Tick(true,1);
                Check(!gate.Active,"legacy one-minute lock blocked at 4 min 59.999 sec");
                time++; gate.Tick(true,1);
                Check(gate.Active,"idle lock allowed at exactly five minutes");
                gate.Local(); Check(gate.Submit("0714"),"original code accepted after restart");
                Check(!gate.Setup("3917","1111") && gate.Setup("3917","3917") && gate.OnIdle,"unlocked reset needs only matching new codes and retains idle option");
                gate.Arm(true);gate.Local();
                Check(!gate.Setup("8888","8888") && !gate.Submit("0714") && gate.Submit("3917"),"reset blocked in prompt and old code rejected");
                using(var file=new FileStream(settings,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    Check(!gate.Setup("5252","5252") && !gate.IdleOption(false) && gate.OnIdle && gate.StorageError,
                        "failed writes keep prior verifier and preference");
                }
                gate.Arm(true); gate.Local();
                Check(gate.Submit("3917"),"prior code still usable after failed write");
            }
            using(var gate=Persistent()) {
                gate.Arm(true); gate.Local();
                Check(gate.OnIdle && gate.Submit("3917") && gate.IdleOption(false),"replacement code survived and idle lock can be disabled");
            }
            using(var gate=Persistent()) {
                time+=1200000; gate.Tick(true,5);
                Check(gate.Configured && !gate.Active && !gate.OnIdle,"disabled preference survives restart");
            }
            File.WriteAllText(settings,"damaged");
            using(var gate=Persistent()) {
                Check(gate.StorageError && !gate.Configured && !gate.Active && !gate.OnIdle,"unreadable settings start open with app lock disabled");
                Check(gate.Setup("8291","8291") && gate.IdleOption(true),"new code repairs unreadable verifier without old code");
                gate.Arm(true);
            }
        }
        void AcrossProcess(Guid id) {
            Fresh(); w.Manual(false); console=ConsoleState.Locked; w.Tick();
            var info=new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath,
                "--restart-check "+id.ToString("N")) { UseShellExecute=false,CreateNoWindow=true };
            using(var child=Process.Start(info)) {
                if(!child.WaitForExit(15000)) throw new TimeoutException("restart check timed out");
                Check(child.ExitCode==0 && !File.Exists(path),"second process starts open, preserves verifier and preference, locks only at five minutes");
            }
        }
        internal static int RestartCheck(string key) {
            Guid id;
            if(!Guid.TryParseExact(key,"N",out id)) return 54;
            var test=new WorkflowTests();
            test.home=Path.Combine(Path.GetTempPath(),Prefix+id.ToString("N"));
            test.path=Path.Combine(test.home,"brightness-restore.txt");
            try {
                if(!File.Exists(test.path) || Ticket.Load(test.path).State!=Phase.Parked) return 55;
                test.p=new Fake(); test.console=ConsoleState.Open; test.Start(); test.w.Tick();
                test.time=16000; test.w.Tick();
                using(var gate=test.Persistent()) {
                    if(gate.Active || !gate.Configured || !gate.OnIdle) return 56;
                    test.time+=299999; gate.Tick(true,5);
                    if(gate.Active) return 58;
                    test.time++; gate.Tick(true,5);
                    if(!gate.Active) return 59;
                    gate.Local(); if(!gate.Submit("8291")) return 60;
                    return test.Clear && test.p.Level==73 && test.p.Writes==0 ? 0 : 57;
                }
            } catch(Exception) { return 58; }
        }
        internal static int Run() {
            var test=new WorkflowTests();
            Guid id=Guid.NewGuid();
            test.home=Path.Combine(Path.GetTempPath(),Prefix+id.ToString("N"));
            test.path=Path.Combine(test.home,"brightness-restore.txt");
            try {
                Directory.CreateDirectory(test.home);
                test.Scenarios();
                test.SoftLockChecks();
                test.NativeHandoffChecks();
                test.DisplayChecks();
                test.PowerChecks();
                test.PreferenceChecks();
                test.AcrossProcess(id);
                Console.WriteLine("PASS "+test.count+" isolated checks");
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 50; }
            finally {
                File.Delete(test.path);
                File.Delete(test.path+".new");
                File.Delete(Path.Combine(test.home,Preferences.CodeFile));
                File.Delete(Path.Combine(test.home,"allow-display-sleep"));
                File.Delete(Path.Combine(test.home,"idle-minutes.txt"));
                Directory.Delete(test.home,false);
            }
        }
    }
}