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
[assembly: System.Reflection.AssemblyFileVersion("0.4.0.0")]
[assembly: System.Reflection.AssemblyVersion("0.4.0.0")]

namespace AgenticNights {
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

        private const int SystemRequired = 1;
        private readonly SafeFileHandle handle;
        private bool enabled;
        public PowerRequest() {
            var reason = new Reason {
                Version = 0, Flags = 1,
                Text = Marshal.StringToHGlobalUni("Agentic Nights: keep the plugged-in workstation available")
            };
            try { handle = PowerCreateRequest(ref reason); }
            finally { Marshal.FreeHGlobal(reason.Text); }
            if (handle == null || handle.IsInvalid) {
                int error = Marshal.GetLastWin32Error();
                if (handle != null) handle.Dispose();
                throw new System.ComponentModel.Win32Exception(error);
            }
        }
        public bool Enabled { get { return enabled; } }
        public void Set(bool desired) {
            if (desired == enabled) return;
            bool ok = desired ? PowerSetRequest(handle, SystemRequired)
                              : PowerClearRequest(handle, SystemRequired);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            enabled = desired;
        }
        public void Dispose() {
            try { if (enabled) Set(false); }
            finally { handle.Dispose(); }
        }
    }


    internal static class Panel {
        private static ManagementObject Get(string cls) {
            using (var q=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM "+cls+" WHERE Active = TRUE"))
            using (var rows=q.Get()) {
                ManagementObject item=null;
                foreach(ManagementObject n in rows) {
                    if(item!=null){item.Dispose();n.Dispose();throw new InvalidOperationException("Expected one internal panel.");}
                    item=n;
                }
                if(item==null) throw new InvalidOperationException("Internal panel unavailable.");
                return item;
            }
        }
        public static byte Current() {
            using(var a=Get("WmiMonitorBrightness")) return (byte)a["CurrentBrightness"];
        }
        public static byte Minimum() {
            using(var a=Get("WmiMonitorBrightness")) {
                var lv=(byte[])a["Level"];
                if(lv.Length==0) throw new InvalidOperationException("No supported brightness levels.");
                byte min=lv[0]; foreach(byte x in lv) if(x<min)min=x; return min;
            }
        }
        public static void Set(byte val) {
            using(var a=Get("WmiMonitorBrightnessMethods"))
            using(var p=a.GetMethodParameters("WmiSetBrightness")) {
                p["Timeout"]=(uint)0; p["Brightness"]=val;
                using(var answer=a.InvokeMethod("WmiSetBrightness",p,null))
                    if(answer!=null && answer.Properties["ReturnValue"]!=null && Convert.ToUInt32(answer["ReturnValue"])!=0) throw new InvalidOperationException("Windows rejected the brightness level.");
            }
            for(int attempt=0; attempt<20; attempt++) {
                if(Current()==val) return;
                Thread.Sleep(80);
            }
            throw new InvalidOperationException("Windows did not confirm the target brightness.");
        }
        private static string Marker { get { return Path.Combine(Program.Home,"brightness-restore.txt"); } }
        public static bool Dimmed { get { return File.Exists(Marker); } }
        public static void Dim() {
            if(Dimmed) return;
            byte level=Current(), low=Minimum();
            if(level==low) return;
            File.WriteAllText(Marker, level.ToString()+","+low.ToString());
            try { Set(low); }
            catch {
                // A provider that applied the setting before it failed still needs recovery.
                Restore();
                throw;
            }
        }
        public static void Restore() {
            if(!Dimmed) return;
            var r=File.ReadAllText(Marker).Split(',');
            byte prior,dim;
            if(r.Length!=2||!byte.TryParse(r[0],out prior)||!byte.TryParse(r[1],out dim)||prior>100||dim>100)
                throw new InvalidOperationException("Invalid saved brightness value.");
            if(Current()==dim) Set(prior);
            // Respect any brightness setting the user already changed.
            File.Delete(Marker);
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LastInput input);
        public static bool IdleFor(int minutes) {
            var info=new LastInput {Size=(uint)Marshal.SizeOf(typeof(LastInput))};
            return GetLastInputInfo(ref info) && unchecked((uint)Environment.TickCount-info.Time)>=(uint)(minutes*60000);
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
    internal sealed class SessionState {
        public bool Locked { get; private set; }
        public bool Update(SessionSwitchReason reason) {
            if(reason==SessionSwitchReason.SessionLock) Locked=true;
            else if(reason==SessionSwitchReason.SessionUnlock) Locked=false;
            else return false;
            return true;
        }
        public bool MayAutoDim { get { return !Locked; } }
    }
    internal sealed class Tray : ApplicationContext {
        private readonly PowerRequest request = new PowerRequest();
        private readonly NotifyIcon icon;
        private readonly ToolStripMenuItem toggle;
        private readonly System.Windows.Forms.Timer timer;
        private bool policy = true;
        private bool autoDim;
        private int intervalMinutes = 15;
        private DateTime dimAfter;
        private Icon trayImage;
        private readonly SessionState session = new SessionState();
        private readonly Control eventSink;
        private readonly NightShortcut hotkey;
        private bool exitAfterLock;
        private const string NoDim = "auto-dim-off";
        private string panelError = "";
        private string previous;

        [DllImport("user32.dll", SetLastError=true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool LockWorkStation();

        public Tray() {
            policy = !File.Exists(Path.Combine(Program.Home, "paused"));
            try { Panel.Restore(); } catch (Exception ex) { panelError = ex.GetType().Name; }
            string noDim = Path.Combine(Program.Home, NoDim);
            autoDim = !File.Exists(noDim);
            var intervalPath = Path.Combine(Program.Home, "idle-minutes.txt");
            int configured;
            if (File.Exists(intervalPath) && int.TryParse(File.ReadAllText(intervalPath), out configured) && configured >= 1 && configured <= 1440) intervalMinutes = configured;
            dimAfter = DateTime.UtcNow.AddMinutes(intervalMinutes);
            var menu = new ContextMenuStrip();
            toggle = new ToolStripMenuItem("Keep awake on AC", null, delegate {
                policy = !policy;
                string marker = Path.Combine(Program.Home, "paused");
                if (policy) File.Delete(marker); else File.WriteAllText(marker, "");
                Apply();
            });
            menu.Items.Add(toggle);
            var automatic = new ToolStripMenuItem("Auto-dim built-in panel on AC");
            automatic.Checked = autoDim;
            automatic.Click += delegate {
                autoDim = !autoDim;
                if (autoDim) File.Delete(noDim); else File.WriteAllText(noDim,"");
                automatic.Checked = autoDim;
                dimAfter = DateTime.UtcNow.AddMinutes(intervalMinutes);
                if (!autoDim && Panel.Dimmed) RequestNativeLock();
                Apply();
            };
            menu.Items.Add(automatic);
            var intervalMenu = new ToolStripMenuItem("Idle delay: " + intervalMinutes + " min");
            foreach(int option in new[] {5,10,15,30,60}) {
                int selected=option;
                var choice=new ToolStripMenuItem(selected+" min");
                choice.Checked = selected==intervalMinutes;
                choice.Click += delegate {
                    File.WriteAllText(intervalPath,selected.ToString());
                    intervalMinutes=selected;
                    dimAfter=DateTime.UtcNow.AddMinutes(intervalMinutes);
                    intervalMenu.Text="Idle delay: "+intervalMinutes+" min";
                    foreach(ToolStripMenuItem item in intervalMenu.DropDownItems) item.Checked = item == choice;
                    Apply();
                };
                intervalMenu.DropDownItems.Add(choice);
            }
            menu.Items.Add(intervalMenu);
            menu.Items.Add("Dim built-in panel now", null, delegate { SetPanel(true); Apply(); });
            menu.Items.Add("Restore with Windows sign-in", null, delegate { if (Panel.Dimmed) RequestNativeLock(); });
            menu.Items.Add("Lock Windows now", null, delegate { RequestNativeLock(); });
            menu.Items.Add("Exit (release sleep prevention)", null, delegate {
                if (Panel.Dimmed && !session.Locked) { exitAfterLock = true; if (!RequestNativeLock()) exitAfterLock=false; }
                else ExitThread();
            });
            trayImage = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            icon = new NotifyIcon { Icon = trayImage ?? SystemIcons.Application, ContextMenuStrip = menu };
            icon.MouseClick += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) ToggleDim();
            };
            eventSink=new Control();
            var hwnd=eventSink.Handle;
            hotkey=new NightShortcut(ToggleDim);
            SystemEvents.SessionSwitch += OnSessionSwitch;
            Apply();
            icon.Visible = true;
            timer = new System.Windows.Forms.Timer { Interval = 4000 };
            timer.Tick += delegate { Apply(); };
            timer.Start();
        }

        private void ToggleDim() {
            if (session.Locked) return;
            if (Panel.Dimmed) RequestNativeLock();
            else { SetPanel(true); Apply(); }
        }

        private bool RequestNativeLock() {
            if (LockWorkStation()) return true;
            // Failure must never brighten the unlocked desktop.
            icon.ShowBalloonTip(3500,"Agentic Nights","Windows did not accept the lock request. Use Win+L.",ToolTipIcon.Warning);
            return false;
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) {
            if (e.Reason != SessionSwitchReason.SessionLock && e.Reason != SessionSwitchReason.SessionUnlock) return;
            if (eventSink.IsDisposed) return;
            try {
                eventSink.BeginInvoke((Action)delegate {
                    if (!session.Update(e.Reason)) return;
                    // Only the real Windows lock event authorizes restoration to show the
                    // native sign-in screen. LockWorkStation returning true is not enough.
                    if (session.Locked) {
                        if (Panel.Dimmed) SetPanel(false);
                        if (exitAfterLock) ExitThread();
                    } else dimAfter=DateTime.UtcNow.AddMinutes(intervalMinutes);
                    if (!exitAfterLock) Apply();
                });
            } catch (InvalidOperationException) { }
        }

        private void SetPanel(bool dim) {
            try {
                if (dim) Panel.Dim();
                else { Panel.Restore(); dimAfter = DateTime.UtcNow.AddMinutes(intervalMinutes); }
                panelError="";
            }
            catch(Exception ex) { panelError=ex.GetType().Name; dimAfter=DateTime.UtcNow.AddMinutes(intervalMinutes); }
        }

        private void Apply() {
            var line = SystemInformation.PowerStatus.PowerLineStatus;
            string detail = "";
            try { request.Set(policy && line == PowerLineStatus.Online); }
            catch (Exception ex) { detail = "; power API error=" + ex.GetType().Name; }
            if (Panel.Dimmed && line != PowerLineStatus.Online) SetPanel(false);
            else if (session.MayAutoDim && autoDim && policy && !Panel.Dimmed && line == PowerLineStatus.Online && DateTime.UtcNow >= dimAfter && Panel.IdleFor(intervalMinutes)) SetPanel(true);
            toggle.Checked = policy;
            icon.Text = request.Enabled ? "Agentic Nights: awake on AC" : "Agentic Nights: sleep prevention off";
            string current = "ac=" + line + "; enabled=" + request.Enabled + "; preference=" + policy + "; lock=" + session.Locked + "; hotkey=" + hotkey.Registered + "; idleMinutes=" + intervalMinutes + "; dimmed=" + Panel.Dimmed + "; panelError=" + panelError + detail;
            if (current != previous) { Program.Record("running", current); previous = current; }
        }

        protected override void ExitThreadCore() {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            hotkey.Dispose();
            eventSink.Dispose();
            timer.Stop();
            timer.Dispose();
            icon.Visible = false;
            icon.Dispose();
            if (trayImage != null) trayImage.Dispose();
            SetPanel(false);
            try { request.Dispose(); Program.Record("stopped", "power request released"); }
            catch (Exception ex) { Program.Record("stopped", "release error=" + ex.GetType().Name); }
            base.ExitThreadCore();
        }
    }

    internal static class Program {
        internal static readonly string Home =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgenticNights");
        internal static void Record(string state, string detail) {
            Directory.CreateDirectory(Home);
            string dest = Path.Combine(Home, "status.txt");
            string temp = Path.Combine(Home, "status." + Process.GetCurrentProcess().Id + ".tmp");
            File.WriteAllText(temp, DateTimeOffset.Now.ToString("o") + Environment.NewLine
                + "pid=" + Process.GetCurrentProcess().Id + "; session=" + Process.GetCurrentProcess().SessionId
                + "; state=" + state + "; " + detail + Environment.NewLine);
            if (File.Exists(dest)) File.Replace(temp, dest, null); else File.Move(temp, dest);
        }
        [STAThread]
        private static int Main(string[] args) {
            if (args.Length == 1 && args[0] == "--session-test") {
                var session = new SessionState();
                if (!session.MayAutoDim || session.Update(SessionSwitchReason.RemoteConnect)) return 31;
                if (!session.Update(SessionSwitchReason.SessionLock) || !session.Locked || session.MayAutoDim) return 32;
                if (!session.Update(SessionSwitchReason.SessionUnlock) || session.Locked || !session.MayAutoDim) return 33;
                return 0;
            }
            if (args.Length == 1 && args[0] == "--icon-test") {
                using (var visual = Icon.ExtractAssociatedIcon(Application.ExecutablePath)) return visual != null && visual.Width >= 16 ? 0 : 20;
            }
            if (args.Length == 1 && args[0] == "--restore-brightness") {
                try { Panel.Restore(); return 0; } catch { return 14; }
            }
            if (args.Length == 1 && args[0] == "--dim-test") {
                try {
                    byte current=Panel.Current(), low=Panel.Minimum();
                    if (current==low || Panel.Dimmed) return 15;
                    try { Panel.Dim(); if(Panel.Current()!=low) return 16; }
                    finally { Panel.Restore(); }
                    return Panel.Current()==current ? 0 : 17;
                }
                catch { return 18; }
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
            bool created;
            using (var mutex = new Mutex(true, @"Local\AgenticNights-" + Environment.UserName, out created)) {
                if (!created) return 0;
                try {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new Tray());
                    return 0;
                } catch (Exception e) {
                    Record("failed", e.GetType().Name + ": " + e.Message);
                    return 1;
                }
            }
        }
    }
}
