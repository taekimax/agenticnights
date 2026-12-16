using System;
using System.Runtime.InteropServices;

namespace AgenticNights {
    // DisplayRequired is global. Windows may idle displays only when EVERY
    // active target is confirmed external, including targets in clone mode.
    internal static class DisplayOutputs {
        const uint ActivePaths=2;
        [StructLayout(LayoutKind.Sequential)]
        struct PathInfo {
            public uint SourceLuidLow,SourceLuidHigh,SourceId,SourceMode,SourceStatus;
            public uint TargetLuidLow,TargetLuidHigh,TargetId,TargetMode,Technology;
            public uint Rotation,Scaling,RefreshNumerator,RefreshDenominator,Scanline;
            public uint Available,TargetStatus,Flags;
        }
        // DISPLAYCONFIG_MODE_INFO includes a 48-byte union, unused here.
        [StructLayout(LayoutKind.Sequential,Size=64)]
        struct ModeInfo { public uint Type; }
        [DllImport("user32.dll")]
        static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
        [DllImport("user32.dll")]
        static extern int QueryDisplayConfig(uint flags,ref uint pathCount,[Out] PathInfo[] paths,
            ref uint modeCount,[Out] ModeInfo[] modes,IntPtr topology);
        internal static uint[] Read() {
            uint np,nm;
            if(GetDisplayConfigBufferSizes(ActivePaths,out np,out nm)!=0 ||
                np==0 || nm==0 || np>4096 || nm>16384) return new uint[0];
            var paths=new PathInfo[np];
            if(QueryDisplayConfig(ActivePaths,ref np,paths,ref nm,new ModeInfo[nm],IntPtr.Zero)!=0)
                return new uint[0]; // Retry on the next poll after a dock/undock.
            var ids=new uint[np];
            for(int i=0;i<np;i++) ids[i]=paths[i].Technology;
            return ids;
        }
        internal static bool ExternalOnly(params uint[] outputs) {
            if(outputs.Length==0) return false;
            foreach(uint output in outputs) {
                switch(output) {
                    case 0: case 4: case 5: case 10: case 12:
                        break; // VGA, DVI, HDMI, external DisplayPort or external UDI
                    default: return false; // embedded, indirect or unknown
                }
            }
            return true;
        }
        internal static bool MustKeep(bool preference,bool externalOnly) {
            return preference || !externalOnly;
        }
    }
}