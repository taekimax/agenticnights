using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AgenticNights {
    // The two dialogs use only app-owned controls. The code is never written to disk.
    internal sealed class CodePanel : System.Windows.Forms.Panel {
        readonly TextBox entry;
        readonly Label status;
        static readonly Color Ink=Color.FromArgb(239,242,255);
        static readonly Color Quiet=Color.FromArgb(177,187,210);
        readonly Button submit,back;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr window);
        internal void Fit(Form owner) {
            float scale=GetDpiForWindow(owner.Handle)/96f;
            var area=Screen.FromHandle(owner.Handle).Bounds;
            scale=Math.Min(scale,Math.Min((area.Width-32f)/Width,(area.Height-90f)/Height));
            if(scale<=0 || Math.Abs(scale-1f)<0.01f) return;
            Size=new Size((int)(Width*scale),(int)(Height*scale));
            foreach(Control item in Controls) {
                var r=item.Bounds;
                item.Font=new Font(item.Font.FontFamily,item.Font.Size*scale,item.Font.Style,GraphicsUnit.Pixel);
                item.Bounds=new Rectangle((int)(r.Left*scale),(int)(r.Top*scale),
                    (int)(r.Width*scale),(int)(r.Height*scale));
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var fill=new SolidBrush(Color.FromArgb(36,42,58)))
            using(var edge=new Pen(Color.FromArgb(94,108,153))) {
                foreach(Control c in Controls) if(c is TextBox) {
                    var box=Rectangle.Inflate(c.Bounds,3,3);
                    e.Graphics.FillRectangle(fill,box);
                    e.Graphics.DrawRectangle(edge,box);
                }
            }
        }
        internal void FocusEntry() { entry.Focus(); }
        internal void Bind(Form owner) {
            owner.AcceptButton=submit; owner.CancelButton=back;
        }
        Label Caption(string text,int y,int height,Color color) {
            var label=new Label { Text=text,ForeColor=color,AutoSize=false,
                Bounds=new Rectangle(24,y,352,height),TextAlign=ContentAlignment.MiddleLeft };
            Controls.Add(label); return label;
        }
        TextBox Field(string label,int y) {
            var box=new TextBox { AccessibleName=label,UseSystemPasswordChar=true,MaxLength=12,
                ShortcutsEnabled=false,Bounds=new Rectangle(24,y,352,30),
                BorderStyle=BorderStyle.None,Font=new Font("Segoe UI",20,GraphicsUnit.Pixel),BackColor=Color.FromArgb(36,42,58),ForeColor=Ink };
            Controls.Add(box); return box;
        }
        Button Choice(string text,int x,int width,Color color) {
            var button=new Button { Text=text,Bounds=new Rectangle(x,Height-64,width,40),
                FlatStyle=FlatStyle.Flat,BackColor=color,ForeColor=Ink };
            button.FlatAppearance.BorderSize=0;
            Controls.Add(button); return button;
        }
        internal CodePanel(SoftLock gate,bool setup,Action done,Action cancel) {
            Font=new Font("Segoe UI",14,GraphicsUnit.Pixel);
            Size=new Size(400,setup?384:310);
            BackColor=Color.FromArgb(18,22,34);
            Caption("AGENTIC NIGHTS",16,22,Color.FromArgb(157,177,255));
            Caption(setup?(gate.Configured?"Reset app code":"Choose an app code"):"Unlock displays",40,42,Ink).Font=
                new Font("Segoe UI Semibold",25,GraphicsUnit.Pixel);
            Caption(setup?"Use 4-12 digits, separate from your Windows PIN.\nYou can reset it while the app is unlocked.":
                "Enter your Agentic Nights code.\nThe screens go black after 20 seconds of inactivity.",86,56,Quiet);
            entry=Field(setup?"New app code":"App code",146);
            TextBox repeat=null;
            if(setup) {
                Caption("Confirm code",186,24,Quiet);
                repeat=Field("Confirm app code",214);
            }
            status=Caption("",Height-110,40,Color.FromArgb(255,164,150));
            submit=Choice(setup?"Save code":"Unlock",174,202,Color.FromArgb(68,82,175));
            back=Choice(setup?"Cancel":"Back to black",24,142,Color.FromArgb(40,46,64));
            submit.Click+=delegate {
                bool ok=setup ? gate.Setup(entry.Text,repeat.Text) : gate.Submit(entry.Text);
                if(ok) { done(); return; }
                entry.Clear(); if(repeat!=null) repeat.Clear();
                status.Text=!setup?"Incorrect app code. Try again.":gate.StorageError?
                    "Could not save. Your settings are unchanged.":"Enter the same 4-12 digits twice.";
                entry.Focus();
            };
            back.Click+=delegate { cancel(); };
        }
        internal static void Configure(SoftLock gate) {
            using(var form=new Form { Text="Agentic Nights",FormBorderStyle=FormBorderStyle.FixedDialog,
                StartPosition=FormStartPosition.CenterScreen,MaximizeBox=false,MinimizeBox=false,
                ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.None }) {
                var panel=new CodePanel(gate,true,delegate { form.DialogResult=DialogResult.OK; },
                    delegate { form.DialogResult=DialogResult.Cancel; });
                panel.Fit(form);
                form.ClientSize=panel.Size; form.Controls.Add(panel); panel.Bind(form);
                form.Shown+=delegate { panel.FocusEntry(); };
                form.ShowDialog();
            }
        }
    }

    // Snapshot the active Windows desktop, including negative origins.
    // Mirrored physical monitors share the same desktop rectangle.
    internal sealed class DisplayLayout {
        internal readonly Rectangle[] Bounds;
        internal readonly int Primary;
        internal readonly string Key;
        internal DisplayLayout(Rectangle[] bounds,int primary) {
            if(bounds.Length==0 || primary<0 || primary>=bounds.Length)
                throw new InvalidOperationException("No usable display.");
            Bounds=bounds; Primary=primary;
            Key=primary.ToString();
            foreach(var area in bounds) Key+="|"+area.ToString();
        }
        internal static DisplayLayout Current() {
            var screens=Screen.AllScreens;
            var bounds=new Rectangle[screens.Length];
            int primary=0;
            for(int i=0;i<screens.Length;i++) {
                bounds[i]=screens[i].Bounds;
                if(screens[i].Primary) primary=i;
            }
            return new DisplayLayout(bounds,primary);
        }
        internal void Prepare(List<Curtain> next,bool prompt) {
            foreach(var area in Bounds) {
                var form=new Curtain(area,!prompt);
                next.Add(form);
                form.Prepare();
            }
        }
    }

    internal sealed class LockWindows : IDisposable {
        List<Curtain> windows=new List<Curtain>();
        string layout="";
        internal bool LayoutChanged {
            get {
                try { return layout!=DisplayLayout.Current().Key; }
                catch(InvalidOperationException) { return true; }
            }
        }
        internal void Show(SoftLock gate) {
            if(!gate.Covered) { Dispose(); return; }
            bool prompt=gate.Mode==CoverMode.Prompt;
            var next=new List<Curtain>();
            Curtain primary=null;
            CodePanel panel=null;
            try {
                var screens=DisplayLayout.Current();
                screens.Prepare(next,prompt);
                primary=next[screens.Primary];
                foreach(var form in next) {
                    form.FormClosing+=delegate(object sender,FormClosingEventArgs args) {
                        // Allow standard Windows shutdown, sign-out and task management.
                        if(args.CloseReason==CloseReason.UserClosing) {
                            args.Cancel=true;
                            if(prompt) ((Form)sender).BeginInvoke((Action)gate.Back);
                        }
                    };
                }
                if(prompt) {
                    panel=new CodePanel(gate,false,delegate {},gate.Back);
                    panel.Fit(primary);
                    panel.Location=new Point(Math.Max(0,(primary.Width-panel.Width)/2),
                                             Math.Max(0,(primary.Height-panel.Height)/2));
                    primary.Controls.Add(panel); panel.Bind(primary);
                }
                for(int i=0;i<next.Count;i++) {
                    next[i].Show();
                    next[i].Bounds=screens.Bounds[i];
                    next[i].Verify();
                }
                if(prompt) { primary.Activate(); panel.FocusEntry(); }
                Dispose();
                windows=next; layout=screens.Key;
            } catch {
                foreach(var form in next) form.Dispose();
                throw;
            }
        }
        public void Dispose() {
            foreach(var form in windows) form.Dispose();
            windows.Clear(); layout="";
        }
    }
}