using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgenticNights {
    // Passive curtains must leave the foreground app and its mouse input alone.
    // The interactive mode uses ordinary focus, with no desktop-wide hooks.
    internal sealed class Curtain : Form {
        const int Layered=0x80000, Transparent=0x20, NoActivate=0x08000000;
        const uint Exclude=0x11;
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte alpha,uint flags);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")]
        static extern int GetWindowLong(IntPtr window,int index);
        readonly bool passive;
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get {
                var p=base.CreateParams;
                if(passive) p.ExStyle|=Layered|Transparent|NoActivate;
                return p;
            }
        }
        internal Curtain(Rectangle bounds,bool passive) {
            this.passive=passive;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;
            BackColor=Color.Black; Bounds=bounds;
        }
        internal void Prepare() {
            IntPtr h=Handle;
            if(passive && !SetLayeredWindowAttributes(h,0,255,2))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if(!SetWindowDisplayAffinity(h,Exclude))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            Verify();
        }
        internal void Verify() {
            uint current;
            if(!GetWindowDisplayAffinity(Handle,out current) || current!=Exclude)
                throw new InvalidOperationException("Capture exclusion unavailable.");
            int mask=Transparent|Layered|NoActivate;
            if(passive && (GetWindowLong(Handle,-20)&mask)!=mask)
                throw new InvalidOperationException("Passive style unavailable.");
        }
        internal static int Probe() {
            try {
                foreach(bool passive in new[]{true,false}) {
                    using(var form=new Curtain(new Rectangle(0,0,64,64),passive)) {
                        form.Prepare();
                        if(form.Visible) throw new InvalidOperationException();
                        Console.WriteLine("PASS hidden cover, passive="+passive+", capture exclusion read back");
                    }
                }
                Console.WriteLine("Connected screens="+Screen.AllScreens.Length);
                return 0;
            } catch(Exception e) { Console.Error.WriteLine(e); return 61; }
        }
    }
}