using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AgenticNights {
    internal sealed class WindowsInput : NativeWindow, IDisposable {
        const uint HeaderOnly=0x10000005, Name=0x20000007;
        const int Input=0xff, SessionChange=0x02b1, QueryEnd=0x11, End=0x16;
        [StructLayout(LayoutKind.Sequential)]
        struct Registration { public ushort Page,Usage; public uint Flags; public IntPtr Window; }
        [StructLayout(LayoutKind.Sequential)]
        struct Header { public uint Type,Size; public IntPtr Device,Param; }
        [StructLayout(LayoutKind.Sequential)]
        struct Device { public IntPtr Handle; public uint Type; }
        [DllImport("user32.dll")]
        static extern bool RegisterRawInputDevices(Registration[] list,uint count,uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr data,uint command,out Header header,ref uint size,uint headerSize);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern uint GetRawInputDeviceInfo(IntPtr device,uint command,StringBuilder name,ref uint size);
        [DllImport("user32.dll",EntryPoint="GetRawInputDeviceInfoW",ExactSpelling=true)]
        static extern uint ReadInfo(IntPtr device,uint command,[In,Out] uint[] info,ref uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputDeviceList([Out] Device[] list,ref uint count,uint size);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint CM_Locate_DevNodeW(out uint node,string id,uint flags);
        [DllImport("cfgmgr32.dll",ExactSpelling=true)]
        static extern uint CM_Get_Parent(out uint parent,uint node,uint flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint CM_Get_Device_IDW(uint node,StringBuilder id,uint size,uint flags);
        [DllImport("kernel32.dll")]
        static extern int WTSGetActiveConsoleSessionId();
        [DllImport("wtsapi32.dll")]
        static extern bool WTSRegisterSessionNotification(IntPtr window,int scope);
        [DllImport("wtsapi32.dll")]
        static extern bool WTSUnRegisterSessionNotification(IntPtr window);
        [DllImport("wtsapi32.dll")]
        static extern bool WTSQuerySessionInformationW(IntPtr server,int session,int info,out IntPtr result,out int bytes);
        [DllImport("wtsapi32.dll")]
        static extern void WTSFreeMemory(IntPtr data);

        static readonly int SessionId=Process.GetCurrentProcess().SessionId;
        internal static ConsoleState ConsoleStatus() {
            if(WTSGetActiveConsoleSessionId()!=SessionId) return ConsoleState.Away;
            IntPtr info; int size;
            if(!WTSQuerySessionInformationW(IntPtr.Zero,SessionId,25,out info,out size))
                return ConsoleState.Unknown;
            try {
                // WTSINFOEXW, x64: Level then 8-byte-aligned Level1 union.
                if(IntPtr.Size!=8 || size<20 || Marshal.ReadInt32(info)!=1 ||
                   Marshal.ReadInt32(info,8)!=SessionId) return ConsoleState.Unknown;
                if(Marshal.ReadInt32(info,12)!=0) return ConsoleState.Away;
                int flags=Marshal.ReadInt32(info,16);
                return flags==0 ? ConsoleState.Locked : flags==1 ? ConsoleState.Open : ConsoleState.Unknown;
            } finally { WTSFreeMemory(info); }
        }

        // Require an actual hardware bus in the device tree. Ignore anonymous,
        // remote, software and unresolvable input. Do not read keys or coordinates.
        internal static bool OnHardwareBus(string id) {
            return id.StartsWith(@"ACPI\",StringComparison.OrdinalIgnoreCase)
                || id.StartsWith(@"USB\",StringComparison.OrdinalIgnoreCase)
                || id.StartsWith(@"BTHENUM\",StringComparison.OrdinalIgnoreCase)
                || id.StartsWith(@"BTHLEDEVICE\",StringComparison.OrdinalIgnoreCase);
        }
        static bool Physical(IntPtr device) {
            if(device==IntPtr.Zero) return false;
            uint n=1024;
            var name=new StringBuilder((int)n);
            if(GetRawInputDeviceInfo(device,Name,name,ref n)==uint.MaxValue) return false;
            string[] parts=name.ToString().Split('#');
            if(parts.Length<4 || parts[0].Length<5) return false;
            string id=parts[0].Substring(4)+"\\"+parts[1]+"\\"+parts[2];
            uint node;
            if(CM_Locate_DevNodeW(out node,id,0)!=0) return false;
            for(int depth=0;depth<10;depth++) {
                if(OnHardwareBus(id)) return true;
                if(!id.StartsWith(@"HID\",StringComparison.OrdinalIgnoreCase) &&
                   !id.StartsWith(@"I2C\",StringComparison.OrdinalIgnoreCase) &&
                   !id.StartsWith(@"BTHLE\",StringComparison.OrdinalIgnoreCase)) return false;
                uint parent;
                if(CM_Get_Parent(out parent,node,0)!=0 ||
                   CM_Get_Device_IDW(parent,name,1024,0)!=0) return false;
                id=name.ToString(); node=parent;
            }
            return false;
        }
        internal static string Probe() {
            uint size=(uint)Marshal.SizeOf(typeof(Device)),count=0;
            GetRawInputDeviceList(null,ref count,size);
            var list=new Device[count];
            uint result=GetRawInputDeviceList(list,ref count,size);
            if(result==uint.MaxValue) throw new InvalidOperationException("Cannot enumerate input.");
            int mice=0,keys=0,pads=0;
            for(int i=0;i<result;i++) {
                if(!Physical(list[i].Handle)) continue;
                if(list[i].Type==0) mice++;
                if(list[i].Type==1) keys++;
                if(list[i].Type==2) {
                    // RID_DEVICE_INFO_HID ends with two USHORT usage values.
                    uint bytes=32;
                    var info=new uint[8]; info[0]=bytes;
                    if(ReadInfo(list[i].Handle,0x2000000b,info,ref bytes)!=uint.MaxValue &&
                       info[5]==0x0005000d) pads++;
                }
            }
            return "physical mice="+mice+" keyboards="+keys+" touchpads="+pads;
        }
        static bool Register(IntPtr target,uint flags,bool pad) {
            var list=pad ? new[]{ new Registration{Page=13,Usage=5,Flags=flags,Window=target} }
                : new[]{new Registration{Page=1,Usage=2,Flags=flags,Window=target},
                        new Registration{Page=1,Usage=6,Flags=flags,Window=target}};
            return RegisterRawInputDevices(list,(uint)list.Length,(uint)Marshal.SizeOf(typeof(Registration)));
        }
        internal static bool Accept(bool console,bool identified,bool physical,uint type,bool pad) {
            return console && identified && physical && (type<2 || (type==2 && pad));
        }
        readonly Action activity;
        readonly Action<bool> session,ending;
        readonly Action endConfirmed;
        readonly Action<PowerNotice> refresh;
        internal static void NotifyPowerOrLayout(int message,long kind,Action<PowerNotice> callback) {
            if(callback==null) return;
            if(message==0x007e) callback(PowerNotice.Refresh); // WM_DISPLAYCHANGE
            if(message!=0x0218) return; // WM_POWERBROADCAST
            if(kind==4) callback(PowerNotice.Suspend);
            else if(kind==0x12) callback(PowerNotice.Resume);
            else if(kind==7) callback(PowerNotice.InteractiveResume);
            else if(kind==10) callback(PowerNotice.Refresh); // PBT_APMPOWERSTATUSCHANGE
        }
        internal readonly bool Listening,Touchpad,Notifications;
        long nextCheck;
        internal WindowsInput(Action input,Action<bool> changed,Action<bool> shutdown,Action confirmed,Action<PowerNotice> refresh=null) {
            activity=input; session=changed; ending=shutdown; endConfirmed=confirmed; this.refresh=refresh;
            // Hidden top-level window receives broadcast shutdown messages.
            CreateHandle(new CreateParams { Caption="Agentic Nights session" });
            Notifications=WTSRegisterSessionNotification(Handle,0);
            Listening=Register(Handle,0x100,false);
            Touchpad=Register(Handle,0x100,true);
        }
        protected override void WndProc(ref Message m) {
            NotifyPowerOrLayout(m.Msg,m.WParam.ToInt64(),refresh);
            if(m.Msg==QueryEnd) {
                ending(true); m.Result=new IntPtr(1); return;
            }
            if(m.Msg==End) {
                if(m.WParam==IntPtr.Zero) ending(false);
                else endConfirmed();
                m.Result=IntPtr.Zero; return;
            }
            if(m.Msg==SessionChange && m.LParam.ToInt64()==SessionId) {
                long code=m.WParam.ToInt64();
                if(code==7 || code==8) session(code==7);
            }
            if(m.Msg==Input && Program.Now()>=nextCheck) {
                uint size=(uint)Marshal.SizeOf(typeof(Header));
                Header h;
                if(GetRawInputData(m.LParam,HeaderOnly,out h,ref size,size)==size &&
                   Accept(WTSGetActiveConsoleSessionId()==SessionId,h.Device!=IntPtr.Zero,Physical(h.Device),h.Type,Touchpad)) {
                    nextCheck=Program.Now()+180;
                    activity();
                }
            }
            base.WndProc(ref m);
        }
        public void Dispose() {
            if(Notifications) WTSUnRegisterSessionNotification(Handle);
            if(Listening) Register(IntPtr.Zero,1,false);
            if(Touchpad) Register(IntPtr.Zero,1,true);
            DestroyHandle();
        }
    }
}