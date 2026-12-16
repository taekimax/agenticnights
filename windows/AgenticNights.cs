using System;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Agentic Nights for Windows")]
[assembly: System.Reflection.AssemblyProduct("Agentic Nights")]
[assembly: System.Reflection.AssemblyFileVersion("0.11.0.0")]
[assembly: System.Reflection.AssemblyVersion("0.11.0.0")]

namespace AgenticNights {
    // Windows counts each request. Update only the parts that changed.
    // Native lock, session switches and low battery always release the display request.
    internal sealed class PowerState {
        internal const int DisplayRequired=0, SystemRequired=1;
        readonly Action<int,bool> change;
        internal bool SystemOn { get; private set; }
        internal bool DisplayOn { get; private set; }
        internal PowerState(Action<int,bool> change) { this.change=change; }
        internal void Apply(bool awake,bool keepDisplays,ConsoleState console) {
            bool displays=awake && keepDisplays && (console==ConsoleState.Open ||
                (console==ConsoleState.Unknown && DisplayOn));
            if(awake && !SystemOn) { change(SystemRequired,true); SystemOn=true; }
            try {
                if(displays!=DisplayOn) { change(DisplayRequired,displays); DisplayOn=displays; }
            } finally {
                if(!awake && SystemOn) { change(SystemRequired,false); SystemOn=false; }
            }
        }
    }

    internal sealed class PowerRequest : IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        private struct Reason {
            public uint Version, Flags;
            // The union's simple-string arm occupies the first pointer. Reserve
            // the remainder of the union so the Win32 structure is correctly sized.
            public IntPtr Text;
            public uint ReasonId, StringCount;
            public IntPtr ReasonStrings;
        }
        [DllImport("kernel32.dll", SetLastError=true)]
        private static extern SafeFileHandle PowerCreateRequest(ref Reason context);
        [DllImport("kernel32.dll", SetLastError=true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerSetRequest(SafeFileHandle h, int type);
        [DllImport("kernel32.dll", SetLastError=true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerClearRequest(SafeFileHandle h, int type);

        private readonly SafeFileHandle handle;
        readonly PowerState state;
        public PowerRequest() {
            state=new PowerState(Change);
            var reason = new Reason {
                Version = 0, Flags = 1,
                Text = Marshal.StringToHGlobalUni("Agentic Nights: keep the workstation available")
            };
            try { handle = PowerCreateRequest(ref reason); }
            finally { Marshal.FreeHGlobal(reason.Text); }
            if (handle == null || handle.IsInvalid) {
                int error = Marshal.GetLastWin32Error();
                if (handle != null) handle.Dispose();
                throw new System.ComponentModel.Win32Exception(error);
            }
        }
        public bool Enabled { get { return state.SystemOn; } }
        public bool Displays { get { return state.DisplayOn; } }
        public void Set(bool desired,bool displays=false,ConsoleState console=ConsoleState.Unknown) {
            state.Apply(desired,displays,console);
        }
        private void Change(int type,bool desired) {
            bool ok=desired ? PowerSetRequest(handle,type) : PowerClearRequest(handle,type);
            if(!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        public void Dispose() {
            try { Set(false); }
            finally { handle.Dispose(); }
        }
    }


    internal sealed class Panel : IPanel {
        private static ManagementObject Get(string cls) {
            using (var q=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM "+cls+" WHERE Active = TRUE"))
            using (var rows=q.Get()) {
                ManagementObject item=null;
                foreach(ManagementObject n in rows) {
                    if(item!=null){item.Dispose();n.Dispose();throw new InvalidOperationException("Expected one internal panel.");}
                    item=n;
                }
                if(item==null && cls!="WmiMonitorBrightness") throw new InvalidOperationException("Internal panel unavailable.");
                return item;
            }
        }
        public Reading Read() {
            using(var a=Get("WmiMonitorBrightness")) {
                if(a==null) return null;
                var lv=(byte[])a["Level"];
                if(lv==null || lv.Length==0) throw new InvalidOperationException("No supported brightness levels.");
                byte min=lv[0]; foreach(byte x in lv) if(x<min)min=x;
                return new Reading((string)a["InstanceName"],(byte)a["CurrentBrightness"],min);
            }
        }
        public void Wait() { Thread.Sleep(80); }
        public void Write(string id,byte val) {
            using(var a=Get("WmiMonitorBrightnessMethods")) {
                if(!String.Equals(id,(string)a["InstanceName"],StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Brightness provider changed.");
                using(var p=a.GetMethodParameters("WmiSetBrightness")) {
                    p["Timeout"]=(uint)0; p["Brightness"]=val;
                    using(var answer=a.InvokeMethod("WmiSetBrightness",p,null))
                        if(answer!=null && answer.Properties["ReturnValue"]!=null && Convert.ToUInt32(answer["ReturnValue"])!=0)
                            throw new InvalidOperationException("Windows rejected the brightness level.");
                }
            }
        }
    }

    internal sealed class NightShortcut : NativeWindow, IDisposable {
        [DllImport("user32.dll", SetLastError=true)]
        private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr h, int id);
        private const int HotKeyMessage=0x0312, ShortcutId=7071;
        private readonly Action action;
        public bool Registered { get; private set; }
        public NightShortcut(Action callback) {
            action=callback;
            CreateHandle(new CreateParams { Caption="Agentic Nights hotkey", Parent=new IntPtr(-3) });
            Registered=RegisterHotKey(Handle,ShortcutId,0x400b,0x42); // Ctrl+Alt+Win+B, no repeat
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==HotKeyMessage && m.WParam.ToInt32()==ShortcutId) { action(); return; }
            base.WndProc(ref m);
        }
        public void Dispose() {
            if(Registered)UnregisterHotKey(Handle,ShortcutId);
            DestroyHandle();
        }
    }
    internal sealed class Tray : ApplicationContext {
        private PowerRequest request = new PowerRequest();
        private bool renewPower,powerWarning;
        private readonly BatteryPolicy battery=new BatteryPolicy(Program.Now,LowBatteryLock.Request);
        private volatile bool pausing;
        private readonly NotifyIcon icon;
        private readonly TrayMenu menu;
        private readonly System.Windows.Forms.Timer timer;
        private bool policy = true;
        private bool autoDim, keepDisplays;
        readonly string displaySetting=Path.Combine(Program.Home,"allow-display-sleep");
        private int intervalMinutes;
        private Icon trayImage,updateImage;
        readonly AppUpdates updates=new AppUpdates(Program.Home);
        internal string UpdateBackup {get;private set;}
        private readonly WindowsInput input;
        private readonly NightShortcut hotkey;
        private readonly Control eventSink;
        private readonly Workflow flow;
        private readonly SoftLock gate;
        private readonly LockWindows covers=new LockWindows();
        private bool configuring;
        private volatile CoverMode currentCover;
        private readonly System.Collections.Concurrent.BlockingCollection<Action> jobs =
            new System.Collections.Concurrent.BlockingCollection<Action>();
        private volatile bool ending, exiting, disposed;
        private int tickPending;
        private long ignoreReleaseUntil;
        private volatile string panelStatus="starting";
        private const string NoDim = "auto-dim-off";
        private string previous;

        public Tray() {
            keepDisplays=Preferences.KeepDisplays(displaySetting);
            policy = !File.Exists(Path.Combine(Program.Home, "paused"));
            flow=new Workflow(Program.Home,new Panel(),Program.Now,WindowsInput.ConsoleStatus);
            gate=new SoftLock(Program.Now,RenderLock,Program.Home);
            flow.StopDimming=delegate { return ending || exiting || pausing || (currentCover!=CoverMode.Dimmed && currentCover!=CoverMode.Black); };
            string noDim = Path.Combine(Program.Home, NoDim);
            autoDim = !File.Exists(noDim);
            var intervalPath = Path.Combine(Program.Home, "idle-minutes.txt");
            intervalMinutes=Preferences.ReadDelay(intervalPath);
            menu=new TrayMenu(delegate(int selected) {
                if(!Preferences.WriteDelay(intervalPath,selected)) {
                    Warn("Could not save the idle delay. The previous delay is unchanged.");
                    return;
                }
                intervalMinutes=selected;
                gate.Local();
                Post(flow.ResetIdle);
                RefreshMenu();
                Apply();
            });
            menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs args) {
                if(gate.Active) { args.Cancel=true; gate.Local(); return; }
                RefreshMenu();
            };
            menu.LockNow.Click+=delegate {
                if(gate.Active) gate.Local();
                else if(CanLock() && Supply.Read().Eligible) {
                    ignoreReleaseUntil=Program.Now()+750;
                    gate.Arm(true);
                } else Warn("App lock requires a local console, hardware input and AC power or at least 20% battery.");
            };
            menu.Dim.Click+=delegate { Manual(false); };
            menu.Restore.Click+=delegate { LocalWork(); };
            menu.Awake.Click+=delegate {
                gate.Local();
                policy = !policy;
                string marker = Path.Combine(Program.Home, "paused");
                if (policy) File.Delete(marker); else File.WriteAllText(marker, "");
                RefreshMenu(); Apply();
            };
            menu.KeepDisplays.Click+=delegate { SetDisplayPower(true); };
            menu.AllowSleep.Click+=delegate { SetDisplayPower(false); };
            menu.IdleLock.Click+=delegate {
                if(!gate.IdleOption(!gate.OnIdle)) {
                    Warn("Could not save the idle lock setting. The previous setting is unchanged.");
                    return;
                }
                Post(flow.ResetIdle); RefreshMenu(); Apply();
            };
            menu.AutoDim.Click+=delegate {
                gate.Local();
                autoDim = !autoDim;
                if (autoDim) File.Delete(noDim); else File.WriteAllText(noDim,"");
                Post(autoDim ? (Action)flow.ResetIdle : flow.Activity);
                RefreshMenu(); Apply();
            };
            menu.Code.Click+=delegate {
                if(gate.Active || configuring) return;
                gate.Local();
                configuring=true;
                try { CodePanel.Configure(gate); }
                finally { configuring=false; gate.Local(); Post(flow.ResetIdle); RefreshMenu(); }
            };
            menu.Automatic.Click+=delegate {
                if(!updates.Toggle()) Warn("Could not save automatic update checks.");
                RefreshUpdates();
            };
            menu.Check.Click+=delegate { CheckUpdates(); };
            menu.Install.Click+=delegate { InstallUpdate(); };
            menu.Quit.Click+=delegate {
                if(ending || exiting) return;
                if(gate.Active) { gate.Local(); return; }
                gate.Local();
                exiting=true;
                Release();
                Post(delegate {
                    flow.Activity();
                    eventSink.BeginInvoke((Action)delegate { ExitThread(); });
                },true);
            };
            trayImage = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            icon = new NotifyIcon { Icon = trayImage ?? SystemIcons.Application, ContextMenuStrip = menu };
            icon.MouseClick += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) Manual(true);
            };
            eventSink=new Control();
            var hwnd=eventSink.Handle;
            hotkey=new NightShortcut(delegate { Manual(true); });
            input=new WindowsInput(delegate {
                if(!ending && !exiting && !pausing && Program.Now()>=ignoreReleaseUntil) LocalWork();
            },delegate(bool locked) {
                if(ending || exiting) return;
                var state=WindowsInput.ConsoleStatus();
                gate.ObserveSession(state,locked);
                if(!gate.Active && state!=ConsoleState.Away)
                    Post(delegate { flow.Session(locked); });
            },
            Shutdown,delegate { ending=true; Release(); },PowerChanged);
            var worker=new Thread(Work) { IsBackground=true, Name="Agentic Nights panel" };
            worker.Start();
            RefreshMenu();
            Apply();
            icon.Visible = true;
            if(gate.StorageError) Warn("Saved code unavailable. App lock is off. Set a new code in the tray menu.");
            timer = new System.Windows.Forms.Timer { Interval = 2000 };
            timer.Tick += delegate {
                Apply();
                if(!ending && !exiting && !pausing && updates.Due(DateTime.UtcNow)) CheckUpdates();
            };
            timer.Start();
        }

        // All callbacks enqueue work. A stalled WMI provider cannot hold up
        // WM_QUERYENDSESSION, the native lock screen or the tray message pump.
        private void Post(Action job,bool urgent=false) {
            if(disposed || (!urgent && (ending || exiting))) return;
            jobs.Add(job);
        }
        private void Work() {
            foreach(Action job in jobs.GetConsumingEnumerable()) {
                try { job(); flow.Error=""; }
                catch(Exception e) {
                    flow.Error=e.GetType().Name;
                    if(exiting && !ending) {
                        eventSink.BeginInvoke((Action)delegate {
                            exiting=false;
                            icon.ShowBalloonTip(3500,"Agentic Nights","Restore failed. Retrying in the background.",ToolTipIcon.Warning);
                        });
                    }
                }
                panelStatus=flow.State+"; panelError="+flow.Error;
            }
        }
        private void PowerChanged(PowerNotice notice) {
            if(disposed || ending || exiting) return;
            bool woke=battery.PowerChange(notice,gate);
            pausing=battery.Suspended;
            if(pausing) {
                // Do not wait on WMI or reveal the desktop as Windows suspends.
                Release();
                Post(flow.Activity);
                return;
            }
            if(woke) {
                renewPower=true;
                Post(flow.Activity); // Also recovers missed suspend and failed writes.
            }
            eventSink.BeginInvoke((Action)Apply);
        }
        private bool CanLock() {
            return !pausing && !configuring && !ending && !exiting && input.Listening &&
                   WindowsInput.ConsoleStatus()==ConsoleState.Open;
        }
        private void Warn(string message) {
            icon.ShowBalloonTip(5000,"Agentic Nights",message,ToolTipIcon.Warning);
        }
        private void SetDisplayPower(bool keep) {
            if(keep==keepDisplays) return;
            if(!keep && !DisplayOutputs.ExternalOnly(DisplayOutputs.Read())) { RefreshMenu(); return; }
            if(!Preferences.SaveDisplayPower(displaySetting,keep)) {
                Warn("Could not save display power. The previous setting is unchanged.");
                return;
            }
            keepDisplays=keep;
            RefreshMenu(); Apply();
        }
        private bool MayInstall() {
            return !disposed && !ending && !exiting && !pausing && !configuring && !gate.Covered &&
                !RecoveryPending() && WindowsInput.ConsoleStatus()==ConsoleState.Open;
        }
        private void RefreshUpdates() {
            if(disposed) return;
            menu.ShowUpdates(updates,updates.Offer!=null && MayInstall());
            var image=trayImage ?? SystemIcons.Application;
            if(updates.Offer!=null) {
                if(updateImage==null) updateImage=TrayMenu.WithUpdateBadge(image);
                image=updateImage;
            }
            if(icon.Icon!=image) icon.Icon=image;
        }
        private async void CheckUpdates() {
            if(updates.Busy || disposed || exiting || ending) return;
            var check=updates.Check();
            RefreshUpdates();
            await check;
            RefreshUpdates();
        }
        private async void InstallUpdate() {
            var chosen=updates.Offer;
            if(chosen==null || updates.Busy || !MayInstall()) return;
            if(MessageBox.Show("Download Agentic Nights "+chosen.Version+" from GitHub, install it and restart the app?",
                    "Agentic Nights",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2)!=DialogResult.Yes || !MayInstall() || updates.Offer!=chosen) return;
            try {
                var download=updates.Download(chosen);
                RefreshUpdates();
                var bytes=await download;
                // Discovery and download never hold a blackout off. If the
                // desktop became covered, require another explicit choice.
                if(!MayInstall()) return;
                UpdateBackup=AppUpdates.Replace(Application.ExecutablePath,bytes,chosen);
                exiting=true;
                Release();
                ExitThread();
            } catch(Exception) {
                if(MayInstall()) Warn("Update did not complete. Check the release and the app folder, then try again.");
            } finally { RefreshUpdates(); }
        }
        private void RefreshMenu() {
            RefreshUpdates();
            menu.UpdateState(gate.Configured,gate.OnIdle,autoDim,policy,
                Supply.Read().Eligible,
                input.Listening,gate.Dimmed || RecoveryPending(),
                intervalMinutes,hotkey.Registered,keepDisplays,DisplayOutputs.ExternalOnly(DisplayOutputs.Read()));
        }
        private bool RecoveryPending() {
            return File.Exists(Path.Combine(Program.Home,"brightness-restore.txt"));
        }
        private void RenderLock(CoverMode mode) {
            try {
                currentCover=mode;
                covers.Show(gate);
                // Show black first. Delay hardware work until the worker is free.
                Post(delegate {
                    if(mode!=currentCover) return;
                    if(mode==CoverMode.Black || mode==CoverMode.Dimmed) {
                        if(!Supply.Read().Eligible || pausing) return;
                        flow.PanelAllowed=true;
                        flow.Listening=input.Listening;
                    }
                    flow.Cover(mode);
                });
            } catch(Exception) {
                covers.Dispose(); currentCover=CoverMode.Open;
                if(mode==CoverMode.Dimmed) {
                    gate.Local();
                    Warn("Could not cover every display. Blackout cancelled.");
                } else {
                    gate.Abort();
                    Warn("App lock unavailable. Covers removed and idle locking disabled.");
                }
                Post(flow.Activity); RefreshMenu();
            }
        }
        private void LocalWork() {
            bool covered=gate.Covered;
            gate.Local();
            if(!covered) Post(flow.Activity);
        }
        private void Manual(bool toggle) {
            if(gate.Active) { gate.Local(); return; }
            if(!gate.Dimmed && RecoveryPending()) { Post(flow.Activity); return; }
            bool available=CanLock() && Supply.Read().Eligible;
            gate.Blackout(available,toggle);
            if(gate.Dimmed) ignoreReleaseUntil=Program.Now()+750;
        }
        private void Release() {
            try { request.Set(false); } catch(Exception) { }
        }
        private void Shutdown(bool query) {
            if(disposed) return;
            ending=query;
            if(query) { if(gate.Dimmed) gate.Local(); Release(); Post(flow.BeginEnd,true); }
            else { Post(flow.CancelEnd,true); Apply(); }
        }
        private void Apply() {
            if(disposed || ending || exiting || pausing) return;
            var supply=Supply.Read();
            var line=supply.Line;
            bool eligible=supply.Eligible;
            var console=WindowsInput.ConsoleStatus();
            gate.ObserveSession(console,null);
            if(gate.Dimmed && !input.Listening) gate.Local();
            // Existing covers remain until local use, native lock or sleep.
            bool panelAllowed=eligible || gate.Covered;
            // One UI deadline decides between app lock and passive blackout.
            // The worker only changes panel brightness after the covers succeed.
            gate.Tick(eligible && policy && !configuring && input.Listening &&
                console==ConsoleState.Open,intervalMinutes,autoDim && !RecoveryPending());
            if(gate.Covered && covers.LayoutChanged) RenderLock(gate.Mode);
            int minutes=intervalMinutes;
            string detail="";
            try {
                // Explicit sleep can terminate Windows power requests. Use a fresh
                // handle on resume, even if the cached booleans still say on.
                if(renewPower) {
                    var old=request;
                    request=new PowerRequest();
                    renewPower=false;
                    try { old.Dispose(); } catch(System.ComponentModel.Win32Exception) { }
                }
                bool externalOnly=!keepDisplays && DisplayOutputs.ExternalOnly(DisplayOutputs.Read());
                request.Set(policy && eligible,DisplayOutputs.MustKeep(keepDisplays,externalOnly),console);
                powerWarning=false;
            } catch(Exception ex) {
                detail="; power API error="+ex.GetType().Name;
                if(!powerWarning) Warn("Windows power request failed. Sleep prevention may be unavailable. Retrying.");
                powerWarning=true;
            }
            if(!battery.Handoff(supply,gate,console))
                Warn("Windows lock failed. App lock remains active. Windows may sleep.");
            if(Interlocked.Exchange(ref tickPending,1)==0) {
                Post(delegate {
                    try {
                        flow.PanelAllowed=panelAllowed;
                        flow.Minutes=minutes;
                        flow.Automatic=false; flow.Listening=input.Listening;
                        flow.Tick();
                    } finally { Interlocked.Exchange(ref tickPending,0); }
                });
            }
            if(menu.Visible) RefreshMenu();
            icon.Text = gate.Active ? "Agentic Nights: app locked" : gate.Dimmed ? "Agentic Nights: displays blacked out" : supply.Low ? "Agentic Nights: low battery, sleep allowed" :
                request.Enabled ? (line==PowerLineStatus.Online ? "Agentic Nights: awake on AC" : "Agentic Nights: awake on battery") :
                "Agentic Nights: sleep prevention off";
            string current="ac="+line+"; batteryPercent="+supply.Percent+"; enabled="+request.Enabled+"; preference="+policy+
                "; displaysRequested="+request.Displays+"; hotkey="+hotkey.Registered+"; input="+input.Listening+"; pad="+input.Touchpad+
                "; appLock="+gate.Mode+"; lockOnIdle="+gate.OnIdle+"; notifications="+input.Notifications+"; idleMinutes="+minutes+"; panel="+panelStatus+detail;
            if(current!=previous) { Program.Record("running",current); previous=current; }
        }
        protected override void ExitThreadCore() {
            disposed=true;
            covers.Dispose(); gate.Dispose();
            input.Dispose();
            hotkey.Dispose();
            eventSink.Dispose();
            jobs.CompleteAdding();
            timer.Stop();
            timer.Dispose();
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
            if (trayImage != null) trayImage.Dispose();
            if (updateImage != null) updateImage.Dispose();
            try { request.Dispose(); Program.Record("stopped", "power request released"); }
            catch (Exception ex) { Program.Record("stopped", "release error=" + ex.GetType().Name); }
            base.ExitThreadCore();
        }
    }

    internal static class Program {
        internal static readonly string Home =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgenticNights");
        private static readonly Stopwatch elapsed=Stopwatch.StartNew();
        internal static long Now() { return elapsed.ElapsedMilliseconds; }
        internal static void Record(string state, string detail) {
            try { WriteStatus(state,detail); } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        private static void WriteStatus(string state,string detail) {
            Directory.CreateDirectory(Home);
            string dest = Path.Combine(Home, "status.txt");
            string temp = Path.Combine(Home, "status." + Process.GetCurrentProcess().Id + ".tmp");
            File.WriteAllText(temp, DateTimeOffset.Now.ToString("o") + Environment.NewLine
                + "pid=" + Process.GetCurrentProcess().Id + "; session=" + Process.GetCurrentProcess().SessionId
                + "; state=" + state + "; " + detail + Environment.NewLine);
            if (File.Exists(dest)) File.Replace(temp, dest, null); else File.Move(temp, dest);
        }
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [STAThread]
        private static int Main(string[] args) {
            if(args.Length==0 || (args.Length==1 && args[0]=="--cover-test"))
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            if(args.Length==1 && args[0]=="--update-test") return UpdateTests.Run();
            if(args.Length==1 && args[0]=="--battery-test") return BatteryTests.Run();
            if(args.Length==1 && args[0]=="--menu-test") return MenuTest.Run();
            if(args.Length==1 && args[0]=="--cover-test") return Curtain.Probe();
            if(args.Length==2 && args[0]=="--restart-check") return WorkflowTests.RestartCheck(args[1]);
            if(args.Length==1 && (args[0]=="--workflow-test" || args[0]=="--session-test"))
                return WorkflowTests.Run();
            if(args.Length==1 && args[0]=="--probe") {
                try {
                    var supply=Supply.Read();
                    Console.WriteLine("source="+supply.Line+" percent="+supply.Percent+" eligible="+supply.Eligible);
                    var outputs=DisplayOutputs.Read();
                    Console.WriteLine("Active connector IDs="+String.Join(",",outputs)+" external-only="+DisplayOutputs.ExternalOnly(outputs));
                    var r=new Panel().Read();
                    Console.WriteLine(r==null?"No active WMI panel, using display covers only":"brightness="+r.Value+" minimum="+r.Low+" session="+WindowsInput.ConsoleStatus());
                    Console.WriteLine(WindowsInput.Probe());
                    using(var input=new WindowsInput(delegate{},delegate{},delegate{},delegate{})) {
                        Console.WriteLine("raw input="+input.Listening+" pad="+input.Touchpad+" wts="+input.Notifications);
                        return input.Listening && input.Notifications ? 0 : 41;
                    }
                } catch(Exception ex) { Console.Error.WriteLine(ex); return 42; }
            }
            if (args.Length == 1 && args[0] == "--icon-test") {
                using (var visual = Icon.ExtractAssociatedIcon(Application.ExecutablePath)) return visual != null && visual.Width >= 16 ? 0 : 20;
            }
            if (args.Length == 1 && args[0] == "--self-test") {
                try {
                    using (var p = new PowerRequest()) {
                        p.Set(true);
                        p.Set(true);
                        if (!p.Enabled) return 10;
                        p.Set(false);
                        p.Set(false);
                        return p.Enabled ? 11 : 0;
                    }
                }
                catch (System.ComponentModel.Win32Exception e) { return e.NativeErrorCode == 0 ? 12 : e.NativeErrorCode; }
            }
            if(args.Length!=0) return 64; // Never fall through from a misspelled diagnostic.
            string backup;
            string executable=Application.ExecutablePath;
            bool created;
            using (var mutex = new Mutex(true, @"Local\AgenticNights-" + Environment.UserName, out created)) {
                if (!created) return 0;
                try {
                    Directory.CreateDirectory(Home);
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    var tray=new Tray();
                    Application.Run(tray);
                    backup=tray.UpdateBackup;
                } catch (Exception e) {
                    Record("failed", e.GetType().Name + ": " + e.Message);
                    return 1;
                }
            }
            // Launch after releasing the single-instance mutex.
            if(backup==null) return 0;
            try {
                Process.Start(new ProcessStartInfo(executable) { UseShellExecute=false });
                return 0;
            } catch(Exception) {
                File.Move(executable,backup+".failed");
                File.Move(backup,executable);
                Process.Start(new ProcessStartInfo(executable) { UseShellExecute=false });
                return 1;
            }
        }
    }
}
