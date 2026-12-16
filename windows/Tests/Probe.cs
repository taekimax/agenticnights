// Local review helper. Draw only the two application panels into memory.
using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using AgenticNights;
class Probe {
    [STAThread]
    static int Main() {
        using(var gate=new SoftLock(delegate {return 0;},delegate {}))
        using(var bitmap=new Bitmap(840,410)) {
            using(var g=Graphics.FromImage(bitmap)) g.Clear(Color.Black);
            foreach(bool setup in new[]{true,false}) {
                bool done=false;
                using(var form=new Form())
                using(var panel=new CodePanel(gate,setup,delegate {done=true;},delegate {})) {
                    panel.CreateControl();
                    panel.DrawToBitmap(bitmap,new Rectangle(setup?10:430,12,panel.Width,panel.Height));
                    form.ClientSize=panel.Size;
                    form.Controls.Add(panel);
                    panel.Bind(form);
                    var hidden=form.Handle;
                    if(form.Visible) return 1;

                    var button=(Button)form.AcceptButton;
                    var click=typeof(Button).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance);
                    foreach(var attempt in new[]{"invalid","5048"}) {
                        foreach(Control item in panel.Controls)
                            if(item is TextBox) item.Text=attempt;
                        click.Invoke(button,new object[]{EventArgs.Empty});
                        if(done!=(attempt=="5048")) return 2;
                    }
                    if(setup) { gate.Arm(true); gate.Local(); }
                    else if(gate.Active) return 3;
                }
            }
            bitmap.Save("dialogs.png",System.Drawing.Imaging.ImageFormat.Png);
        }
        Console.WriteLine("PASS hidden setup and prompt control handlers, invalid and valid entries");
        return 0;
    }
}