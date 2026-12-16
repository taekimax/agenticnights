using System;
using System.IO;
using System.Windows.Forms;

namespace AgenticNights {
    // Test entry point runs before constructing Tray or any native power/lock adapter.
    internal static class BatteryTests {
        sealed class PanelFake : IPanel {
            internal byte level=86;
            internal int writes;
            internal bool missing;
            public Reading Read() { return missing ? null : new Reading("test",level,0); }
            public void Write(string id,byte value) { writes++; level=value; }
            public void Wait() {}
        }
        static int passed;
        static void Check(bool ok,string label) {
            if(!ok) throw new Exception("FAIL battery "+label);
            Console.WriteLine("PASS battery "+label);
            passed++;
        }
        internal static int Run() {
            string home=Path.Combine(Path.GetTempPath(),"AgenticNights-battery-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try {
                long time=0;
                int locks=0;
                bool success=true;
                var ac=new Supply(PowerLineStatus.Online,4);
                var ok=new Supply(PowerLineStatus.Offline,20);
                var low=new Supply(PowerLineStatus.Offline,19);
                var unknown=new Supply(PowerLineStatus.Offline,255);
                var zero=new Supply(PowerLineStatus.Offline,0);
                Check(ac.Eligible && !ac.Low,"AC takes precedence even at 4 percent");
                Check(ok.Eligible && !ok.Low && new Supply(PowerLineStatus.Offline,100).Eligible,"20 through 100 percent eligible");
                Check(low.Low && !low.Eligible && zero.Low && !zero.Eligible,"19 and zero allow normal sleep");
                Check(!unknown.Low && !unknown.Eligible && !new Supply(PowerLineStatus.Unknown,8).Low,
                    "unknown readings never trigger automatic Windows lock");
                var power=new PowerState(delegate {});
                var b=new BatteryPolicy(delegate { return time; },delegate { locks++; return success; });
                var panel=new PanelFake();
                var console=ConsoleState.Open;
                var flow=new Workflow(home,panel,delegate{return time;},delegate{return console;})
                    { PanelAllowed=true,Listening=true };
                using(var gate=new SoftLock(delegate {return time;},flow.Cover)) {
                    Action<Supply> apply=delegate(Supply supply) {
                        gate.ObserveSession(console,null);
                        gate.Tick(supply.Eligible && console==ConsoleState.Open,5,true);
                        power.Apply(supply.Eligible,true,console);
                        b.Handoff(supply,gate,console);
                        flow.PanelAllowed=supply.Eligible || gate.Covered;
                        flow.Tick();
                    };
                    apply(ac); apply(ok); time=300000; apply(ok);
                    Check(gate.Dimmed && panel.level==0 && power.SystemOn && power.DisplayOn,
                        "unplug at 20 percent keeps both requests and allows idle blackout");
                    apply(low); apply(low);
                    Check(!power.SystemOn && !power.DisplayOn && gate.Dimmed && panel.level==0 && locks==0,
                        "passive blackout waits for local work or sleep without locking");
                    b.PowerChange(PowerNotice.Suspend,gate);
                    flow.Activity();
                    Check(b.Suspended && panel.level==86 && gate.Dimmed,"suspend restores panel without revealing desktop early");
                    time+=500000;
                    Check(b.PowerChange(PowerNotice.Resume,gate) && !b.Suspended && !gate.Covered,
                        "resume clears passive cover");
                    flow.Activity(); apply(low);
                    Check(panel.writes==2 && locks==0 && !gate.Covered,"resume does not double restore or re-arm at low charge");
                    apply(ok); time+=299999; apply(ok);
                    Check(!gate.Covered,"a full idle interval follows resume");
                    gate.Setup("8472","8472"); gate.IdleOption(true);
                    time+=300000; apply(ok);
                    Check(gate.Active && panel.level==0 && locks==0,"battery idle app lock wins at 20 percent");
                    Check(!b.PowerChange(PowerNotice.InteractiveResume,gate) && gate.Active,
                        "paired user resume cannot dismiss a newly created lock");
                    b.Handoff(low,gate,ConsoleState.Away);
                    b.Handoff(low,gate,ConsoleState.Unknown);
                    b.Handoff(unknown,gate,console);
                    Check(locks==0 && gate.Active,"no native request on a different or uncertain console");
                    success=false;
                    Check(!b.Handoff(low,gate,console) && gate.Active && locks==1,"request failure retains app lock");
                    apply(low); time+=29999; apply(low);
                    Check(locks==1 && gate.Active && !power.SystemOn && !power.DisplayOn,"no request spam or low battery wake hold");
                    success=true; time++; apply(low);
                    Check(locks==2 && gate.Active,"accepted asynchronous lock awaits confirmation");
                    console=ConsoleState.Locked; apply(low); apply(low);
                    Check(!gate.Covered && gate.OnIdle && gate.Configured && panel.level==86 && panel.writes==4 && locks==2,
                        "confirmed Windows lock releases app lock and restores once");
                    console=ConsoleState.Open; apply(low); time+=600000; apply(low);
                    Check(!gate.Covered && locks==2,"no re-lock after native unlock below threshold");
                    apply(ac); gate.Arm(true); gate.Local(); apply(low);
                    Check(locks==3 && gate.Mode==CoverMode.Prompt,"visible code prompt also qualifies for native handoff");
                    b.PowerChange(PowerNotice.Suspend,gate); time+=900000;
                    b.PowerChange(PowerNotice.Resume,gate); apply(ac);
                    Check(!gate.Covered && gate.OnIdle && panel.writes==6,"sleep clears prompt but preserves code and idle preference");
                    gate.Arm(true); panel.missing=true;
                    b.PowerChange(PowerNotice.Suspend,gate);
                    try {flow.Activity();} catch(InvalidOperationException) {}
                    Check(flow.State=="Returning","unavailable panel leaves a durable recovery request");
                    panel.missing=false;
                    b.PowerChange(PowerNotice.Resume,gate); flow.Activity(); apply(ok);
                    Check(!gate.Covered && panel.level==86 && panel.writes==8 && flow.State=="Idle",
                        "resume retries a failed suspend restore exactly once");
                    gate.Arm(true); b.PowerChange(PowerNotice.Resume,gate);
                    Check(!gate.Covered && panel.level==86 && panel.writes==10,"resume recovers even after missed suspend");
                }
                Console.WriteLine("PASS "+passed+" isolated battery checks"); return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex);return 81;}
            finally {
                File.Delete(Path.Combine(home,"brightness-restore.txt"));
                File.Delete(Path.Combine(home,"brightness-restore.txt.new"));
                Directory.Delete(home,false);
            }
        }
    }
}