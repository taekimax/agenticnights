using System;
using System.Drawing;
using System.Windows.Forms;

namespace AgenticNights {
    // Only presentation lives here. The tray owns settings, commands and hardware.
    internal sealed class TrayMenu : ContextMenuStrip {
        internal readonly ToolStripMenuItem LockNow=new ToolStripMenuItem("Lock all displays");
        internal readonly ToolStripMenuItem Dim=new ToolStripMenuItem("Black out all displays");
        internal readonly ToolStripMenuItem Restore=new ToolStripMenuItem("Restore all displays");
        internal readonly ToolStripMenuItem Awake=new ToolStripMenuItem("Keep PC awake");
        internal readonly ToolStripMenuItem Power=new ToolStripMenuItem("Display power");
        internal readonly ToolStripMenuItem KeepDisplays=new ToolStripMenuItem("Keep active for agents");
        internal readonly ToolStripMenuItem AllowSleep=new ToolStripMenuItem("Allow Windows display sleep");
        internal readonly ToolStripMenuItem IdleLock=new ToolStripMenuItem("App lock on idle");
        internal readonly ToolStripMenuItem AutoDim=new ToolStripMenuItem("Black out on idle");
        internal readonly ToolStripMenuItem Delay=new ToolStripMenuItem("Idle delay");
        internal readonly ToolStripMenuItem Code=new ToolStripMenuItem("Set app code...");
        internal readonly ToolStripMenuItem Quit=new ToolStripMenuItem("Exit Agentic Nights");
        readonly Font heading;

        internal TrayMenu(Action<int> chooseDelay) {
            ShowImageMargin=false;
            ShowCheckMargin=true;
            ShowItemToolTips=true;
            heading=new Font(Font,FontStyle.Bold);
            Section("Now",LockNow,Dim,Restore);
            Section("AC or battery 20%+",Awake,Power,IdleLock,AutoDim,Delay);
            Section("App",Code,Quit);
            Power.DropDownItems.Add(KeepDisplays);
            Power.DropDownItems.Add(AllowSleep);
            Power.DropDown.ShowItemToolTips=true;
            KeepDisplays.ToolTipText="Keep all display outputs active, even during blackout. Uses more power.";
            AllowSleep.ToolTipText="Use the Windows display timeout. Screen capture may pause or the desktop layout may change.";
            Awake.ToolTipText="Keep awake on AC or battery at 20% or more. Below 20%, allow sleep and hand app lock to Windows.";
            Delay.ToolTipText="Time without local activity before dimming or app lock.";
            Quit.ToolTipText="Release sleep prevention and close Agentic Nights.";
            foreach(int minutes in new[]{Preferences.Minimum,10,15,30,60}) {
                int selected=minutes;
                var option=new ToolStripMenuItem(selected+" min") { Tag=selected };
                option.Click+=delegate { chooseDelay(selected); };
                Delay.DropDownItems.Add(option);
            }
        }
        void Section(string text,params ToolStripMenuItem[] commands) {
            if(Items.Count>0) Items.Add(new ToolStripSeparator());
            var label=new ToolStripLabel(text) {
                Font=heading, TextAlign=ContentAlignment.MiddleLeft,
                ForeColor=SystemColors.MenuText, AccessibleRole=AccessibleRole.StaticText,
                Padding=new Padding(0,3,0,2)
            };
            Items.Add(label);
            foreach(var command in commands) Items.Add(command);
        }
        internal void UpdateState(bool hasCode,bool idleLock,bool autoDim,bool keepAwake,
                                  bool eligible,bool listening,bool pending,int minutes,bool hotkey,bool keepDisplays=true,bool externalOnly=false) {
            Code.Text=hasCode?"Reset app code...":"Set app code...";
            LockNow.Enabled=eligible && hasCode && listening;
            LockNow.ToolTipText=!hasCode?"Set an app code first.":"Cover all displays and require the app code.";
            Dim.Enabled=eligible && listening && !pending;
            Restore.Enabled=pending;
            Dim.ToolTipText="Cover all displays on AC power or at 20% battery or more. Local input restores them without a code.";
            Restore.ToolTipText="Remove the covers and restore saved panel brightness.";
            string key=hotkey?"Ctrl+Alt+Win+B":"";
            Dim.ShortcutKeyDisplayString=Dim.Enabled?key:"";
            Restore.ShortcutKeyDisplayString=Restore.Enabled?key:"";
            Awake.Checked=keepAwake;
            Awake.Text=keepAwake && !eligible?"Keep PC awake (paused)":"Keep PC awake";
            Power.Enabled=keepAwake;
            bool keep=DisplayOutputs.MustKeep(keepDisplays,externalOnly);
            AllowSleep.Enabled=externalOnly;
            AllowSleep.Text=externalOnly?"Allow Windows display sleep":"Allow sleep (external only)";
            Power.ToolTipText=externalOnly?"Choose how Windows handles display sleep.":
                "Keep active protects the built-in screen. Sleep requires external displays only.";
            Power.Text=keep?"Display power: keep active":"Display power: allow sleep";
            KeepDisplays.Checked=keep;
            AllowSleep.Checked=!keep;
            IdleLock.Enabled=hasCode && keepAwake;
            IdleLock.Checked=idleLock;
            IdleLock.ToolTipText=!hasCode?"Set an app code first.":"Lock all displays instead of blacking them out without a code.";
            // Retain the user's dim preference while app lock takes priority.
            AutoDim.Enabled=keepAwake && !idleLock;
            AutoDim.Checked=autoDim && !idleLock;
            AutoDim.Text=idleLock && autoDim?"Black out on idle (paused)":"Black out on idle";
            AutoDim.ToolTipText=idleLock?"Turn off idle lock to use automatic dimming.":"Black out all displays without asking for a code.";
            Delay.Text="Idle delay: "+minutes+" min";
            foreach(ToolStripMenuItem option in Delay.DropDownItems)
                option.Checked=(int)option.Tag==minutes;
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing && heading!=null) heading.Dispose();
        }
    }
}