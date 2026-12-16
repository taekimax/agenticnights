using System;
using System.IO;
using System.Text;

namespace AgenticNights {
    internal static class Preferences {
        internal const int Minimum=5, Default=15, Maximum=1440;
        internal const string CodeFile="app-lock.dat";
        internal static int Delay(int minutes) {
            return minutes>Maximum ? Default : Math.Max(Minimum,minutes);
        }
        internal static long DelayMs(int minutes) { return Delay(minutes)*60000L; }
        internal static int ReadDelay(string path) {
            try {
                int value;
                return int.TryParse(File.ReadAllText(path),out value) ? Delay(value) : Default;
            } catch(IOException) { return Default; }
              catch(UnauthorizedAccessException) { return Default; }
        }
        internal static void Commit(string path,byte[] data) {
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    output.Write(data,0,data.Length); output.Flush(true);
                }
                if(File.Exists(path)) File.Replace(tmp,path,null);
                else File.Move(tmp,path);
            } catch {
                try {File.Delete(tmp);} catch(IOException) {} catch(UnauthorizedAccessException) {}
                throw;
            }
        }
        internal static bool KeepDisplays(string allowSleepPath) {
            return !File.Exists(allowSleepPath);
        }
        internal static bool SaveDisplayPower(string allowSleepPath,bool keep) {
            try {
                if(keep) File.Delete(allowSleepPath);
                else Commit(allowSleepPath,new byte[0]);
                return true;
            } catch(IOException) {return false;} catch(UnauthorizedAccessException) {return false;}
        }
        internal static bool WriteDelay(string path,int minutes) {
            try { Commit(path,Encoding.ASCII.GetBytes(Delay(minutes).ToString())); return true; }
            catch(IOException) {return false;} catch(UnauthorizedAccessException) {return false;}
        }
        // Version 1 stores an idle flag, a 16-byte salt and a 32-byte hash.
        // Never serialize the active lock or the user-entered code.
        internal static bool Save(string path,byte[] salt,byte[] verifier,bool idle) {
            if(path==null) return true; // isolated in-memory tests
            byte[] data=new byte[50];
            try {
                data[0]=1; data[1]=(byte)(idle?1:0);
                Buffer.BlockCopy(salt,0,data,2,16);
                Buffer.BlockCopy(verifier,0,data,18,32);
                Commit(path,data);
                return true;
            } catch(IOException) {return false;}
              catch(UnauthorizedAccessException) {return false;}
            finally { Array.Clear(data,0,data.Length); }
        }
        internal static bool Load(string path,out byte[] salt,out byte[] verifier,out bool idle) {
            salt=null; verifier=null; idle=false;
            if(path==null) return true;
            byte[] data=null;
            try {
                var length=new FileInfo(path).Length;
                if(length!=50) return false;
                data=File.ReadAllBytes(path);
                if(data.Length!=50 || data[0]!=1 || data[1]>1) return false;
                salt=new byte[16]; verifier=new byte[32];
                Buffer.BlockCopy(data,2,salt,0,16); Buffer.BlockCopy(data,18,verifier,0,32);
                idle=data[1]==1; return true;
            } catch(FileNotFoundException) {return true;}
              catch(IOException) {return false;}
              catch(UnauthorizedAccessException) {return false;}
            finally { if(data!=null) Array.Clear(data,0,data.Length); }
        }
    }
}