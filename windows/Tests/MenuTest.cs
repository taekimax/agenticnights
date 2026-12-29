using System;
using System.Drawing;
using System.Windows.Forms;

namespace AgenticNights {
    internal static class MenuTest {
        static void Assert(bool condition,string name) {
            if(!condition) throw new InvalidOperationException("FAIL "+name);
            Console.WriteLine("PASS menu "+name);
        }
        static void Preview(TrayMenu menu,string name) {
            menu.PerformLayout();
            using(var bitmap=new Bitmap(menu.Width,menu.Height)) {
                menu.DrawToBitmap(bitmap,new Rectangle(Point.Empty,menu.Size));
                bitmap.Save(name,System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        static void HiddenDisplays() {
            var origin=new Rectangle(0,0,960,540);
            var left=new Rectangle(-800,100,800,600);
            // Keep simulated windows within WinForms tracking limits on small CI desktops.
            var above=new Rectangle(0,-480,854,480);
            var one=new DisplayLayout(new[]{origin},0);
            var two=new DisplayLayout(new[]{left,origin},1);
            var three=new DisplayLayout(new[]{left,origin,above},1);
            Assert(one.Key!=two.Key && two.Key!=three.Key && two.Key!=new DisplayLayout(two.Bounds,0).Key &&
                three.Bounds[three.Primary]==origin,"monitor additions, removals and primary changes detected");
            foreach(var layout in new[]{one,two,three,one}) {
                var forms=new System.Collections.Generic.List<Curtain>();
                try {
                    layout.Prepare(forms,false);
                    bool valid=forms.Count==layout.Bounds.Length;
                    for(int i=0;i<forms.Count;i++) {
                        forms[i].Verify();
                        valid &= !forms[i].Visible && forms[i].Bounds==layout.Bounds[i];
                    }
                    Assert(valid,"hidden passive covers for "+forms.Count+" simulated displays");
                } finally { foreach(var form in forms) form.Dispose(); }
            }
        }
        internal static int Run() {
            try {
                Application.EnableVisualStyles();
                HiddenDisplays();
                string events="";
                Action<PowerNotice> refresh=delegate(PowerNotice notice) { events+=notice.ToString()+","; };
                WindowsInput.NotifyPowerOrLayout(0x0218,0x12,refresh);
                WindowsInput.NotifyPowerOrLayout(0x0218,7,refresh);
                WindowsInput.NotifyPowerOrLayout(0x0218,10,refresh);
                WindowsInput.NotifyPowerOrLayout(0x007e,0,refresh);
                WindowsInput.NotifyPowerOrLayout(0x0218,4,refresh);
                Assert(events=="Resume,InteractiveResume,Refresh,Refresh,Suspend,","distinguish suspend, resume and power or layout changes");
                var power=new PowerState(delegate {});
                power.Apply(true,true,ConsoleState.Open);
                power.Apply(true,true,ConsoleState.Unknown);
                Assert(power.DisplayOn,"transient session lookup failure retains an active display request");
                int choice=0;
                using(var menu=new TrayMenu(delegate(int m) {choice=m;})) {
                    var handle=menu.Handle;
                    menu.UpdateState(true,false,true,true,true,true,false,15,true);
                    var a=menu.Items;
                    Assert(a.Count==16 && a[0].Text=="Now" && a[1]==menu.LockNow &&
                        a[2]==menu.Dim && a[3]==menu.Restore && a[4] is ToolStripSeparator &&
                        a[5].Text=="AC or battery 20%+" && a[6]==menu.Awake && a[7]==menu.Power &&
                        a[8]==menu.IdleLock && a[9]==menu.AutoDim && a[10]==menu.Delay && a[11] is ToolStripSeparator &&
                        a[12].Text=="App" && a[13]==menu.Code && a[14]==menu.Updates && a[15]==menu.Quit,"App includes Updates before Exit");
                    Assert(menu.Power.Enabled && menu.Power.DropDownItems.Count==2 && menu.KeepDisplays.Checked &&
                        !menu.AllowSleep.Checked,"default display power for agents");
                    Assert(menu.LockNow.Enabled && menu.Code.Text.StartsWith("Reset") &&
                        menu.AutoDim.Checked && menu.Awake.Checked && !menu.Restore.Enabled &&
                        menu.Dim.Enabled && menu.Dim.ShortcutKeyDisplayString=="Ctrl+Alt+Win+B","configured, idle dim, shortcut");
                    string folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N"));
                    System.IO.Directory.CreateDirectory(folder);
                    try {
                        var updates=new AppUpdates(folder);
                        menu.ShowUpdates(updates,true);
                        Assert(menu.Automatic.Checked && !menu.Install.Available && menu.Check.Enabled,"automatic checks on, no install without an offer");
                        Preview(menu,"menu.png");
                        updates.Accept("99.0 "+new string('0',64),DateTime.UtcNow);
                        menu.ShowUpdates(updates,false);
                        Assert(menu.Updates.Text.Contains("99.0") && !menu.Install.Enabled,"pending offer waits for a visible session");
                        menu.ShowUpdates(updates,true);
                        Assert(menu.Install.Enabled && menu.Install.Available,"explicit install available");
                        using(var image=TrayMenu.WithUpdateBadge(SystemIcons.Application))
                            Assert(image.Width>0,"pending update icon");
                        updates.Accept("none",DateTime.UtcNow);
                        menu.ShowUpdates(updates,true);
                    } finally { System.IO.Directory.Delete(folder,true); }
                    menu.UpdateState(true,true,true,true,true,true,true,10,true,false,true);
                    Assert(!menu.KeepDisplays.Checked && menu.AllowSleep.Checked && menu.Power.Text.Contains("allow sleep"),
                        "Windows display sleep option");
                    Assert(!menu.AutoDim.Enabled && !menu.AutoDim.Checked && menu.AutoDim.Text.Contains("paused") &&
                        menu.IdleLock.Checked && !menu.Dim.Enabled && menu.Restore.Enabled &&
                        menu.Restore.ShortcutKeyDisplayString=="Ctrl+Alt+Win+B","idle lock priority and active restore");
                    Preview(menu,"menu-locked-on-idle.png");
                    menu.UpdateState(true,false,true,true,true,true,false,15,true,false,false);
                    Assert(!menu.AllowSleep.Enabled && menu.KeepDisplays.Checked && !menu.AllowSleep.Checked,
                        "saved sleep choice overridden on internal display");
                    Assert(DisplayOutputs.ExternalOnly(5,10) && !DisplayOutputs.ExternalOnly(5,0x80000000u) &&
                        !DisplayOutputs.ExternalOnly(10,6) && !DisplayOutputs.ExternalOnly(11) &&
                        !DisplayOutputs.ExternalOnly(13) && !DisplayOutputs.ExternalOnly(0xffffffffu) &&
                        !DisplayOutputs.ExternalOnly(),"internal, mixed and unknown outputs stay active");
                    Assert(DisplayOutputs.MustKeep(false,false) && DisplayOutputs.MustKeep(true,true) &&
                        !DisplayOutputs.MustKeep(false,true),"only explicit external-only sleep releases display request");
                    menu.UpdateState(false,false,true,true,true,true,false,5,false);
                    Assert(!menu.LockNow.Enabled && !menu.IdleLock.Enabled && menu.Code.Text.StartsWith("Set") &&
                        menu.AutoDim.Checked && menu.AutoDim.Enabled && menu.Dim.ShortcutKeyDisplayString=="","no code and unavailable shortcut");
                    menu.UpdateState(true,false,true,false,false,true,false,30,true);
                    Assert(!menu.Awake.Checked && !menu.Power.Enabled && !menu.IdleLock.Enabled && !menu.AutoDim.Enabled &&
                        !menu.Dim.Enabled && !menu.LockNow.Enabled,"paused power and low battery");
                    menu.UpdateState(true,false,true,true,false,true,true,15,true);
                    Assert(menu.Awake.Checked && menu.Awake.Text.Contains("paused") && menu.Restore.Enabled &&
                        !menu.Dim.Enabled && !menu.LockNow.Enabled,"low battery still allows manual restore");
                    Preview(menu,"menu-low-battery.png");
                    int[] delays={5,10,15,30,60};
                    Assert(menu.Delay.DropDownItems.Count==delays.Length,"five delay options");
                    for(int i=0;i<delays.Length;i++) {
                        menu.UpdateState(true,false,true,true,true,true,false,delays[i],true);
                        var item=(ToolStripMenuItem)menu.Delay.DropDownItems[i];
                        item.PerformClick();
                        int checks=0;
                        foreach(ToolStripMenuItem o in menu.Delay.DropDownItems) if(o.Checked) checks++;
                        Assert(checks==1 && item.Checked && choice==delays[i],"delay selection "+delays[i]);
                    }
                    Assert(!menu.Visible,"test never opened the live tray");
                }
                return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex);return 70;}
        }
    }
}