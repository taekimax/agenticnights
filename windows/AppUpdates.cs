using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace AgenticNights {
    // Portable Windows builds have a separate stable channel. The manifest
    // supplies a version and digest, never an arbitrary URL or command.
    internal sealed class WindowsRelease {
        internal readonly Version Version;
        internal readonly string Digest;
        internal string Url { get { return "https://github.com/taekimax/agenticnights/releases/download/windows-v"+
            Version+"/AgenticNights.exe"; } }
        WindowsRelease(Version version,string digest) { Version=version; Digest=digest; }

        internal static WindowsRelease Parse(string text,Version installed) {
            text=text.Trim();
            if(text=="none") return null;
            string[] fields=text.Split(' ');
            Version version;
            if(fields.Length!=2 || !Version.TryParse(fields[0],out version) ||
                version.ToString()!=fields[0] || version.Revision!=-1 ||
                fields[1].Length!=64 || !Array.TrueForAll(fields[1].ToCharArray(),Uri.IsHexDigit))
                throw new InvalidDataException("Invalid Windows update feed.");
            var full=new Version(version.Major,version.Minor,Math.Max(0,version.Build),0);
            return full>installed?new WindowsRelease(version,fields[1]):null;
        }
        internal void Verify(byte[] bytes) {
            using(var sha=SHA256.Create()) {
                string hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
                if(!hash.Equals(Digest,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Update checksum mismatch.");
            }
        }
    }

    internal sealed class AppUpdates {
        const string Feed="https://raw.githubusercontent.com/taekimax/agenticnights/main/updates/windows/stable.txt";
        internal static readonly Version Installed=typeof(AppUpdates).Assembly.GetName().Version;
        readonly string disabled,cache;
        readonly Func<string,int,Task<byte[]>> fetch;
        DateTime retry;
        internal DateTime LastSuccess {get;private set;}
        internal WindowsRelease Offer {get;private set;}
        internal bool Busy {get;private set;}
        internal bool Failed {get;private set;}
        internal bool Automatic {get;private set;}

        internal AppUpdates(string home,Func<string,int,Task<byte[]>> fetchBytes=null) {
            fetch=fetchBytes ?? Fetch;
            disabled=Path.Combine(home,"automatic-checks-off");
            cache=Path.Combine(home,"update-result.txt");
            Automatic=!File.Exists(disabled);
            try {
                string[] saved=File.ReadAllLines(cache);
                long ticks;
                if(saved.Length!=3 || saved[0]!=Installed.ToString() || !long.TryParse(saved[1],out ticks)) return;
                DateTime date=new DateTime(ticks,DateTimeKind.Utc);
                if(date>DateTime.UtcNow) return;
                Offer=WindowsRelease.Parse(saved[2],Installed);
                LastSuccess=date;
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
              catch(InvalidDataException) {} catch(ArgumentException) {}
        }
        internal bool Toggle() {
            try {
                if(Automatic) Preferences.Commit(disabled,new byte[0]);
                else File.Delete(disabled);
                Automatic=!Automatic;
                retry=DateTime.MinValue;
                return true;
            } catch(IOException) {return false;} catch(UnauthorizedAccessException) {return false;}
        }
        internal bool Due(DateTime now) {
            return Automatic && !Busy && now>=retry && (now<LastSuccess || now-LastSuccess>=TimeSpan.FromDays(1));
        }
        internal void Accept(string manifest,DateTime now) {
            Offer=WindowsRelease.Parse(manifest,Installed);
            LastSuccess=now;
            Failed=false;
            retry=DateTime.MinValue;
            try {
                Preferences.Commit(cache,Encoding.ASCII.GetBytes(Installed+"\n"+now.Ticks+"\n"+manifest.Trim()));
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        internal void Failure(DateTime now) {
            Failed=true;
            retry=now.AddHours(1);
        }
        static async Task<byte[]> Fetch(string url,int limit) {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            using(var client=new HttpClient()) {
                client.Timeout=TimeSpan.FromSeconds(30);
                client.MaxResponseContentBufferSize=limit;
                return await client.GetByteArrayAsync(url);
            }
        }
        internal async Task Check() {
            if(Busy) return;
            Busy=true;
            try {
                var bytes=await fetch(Feed,1024);
                Accept(Encoding.ASCII.GetString(bytes),DateTime.UtcNow);
            } catch(Exception) { Failure(DateTime.UtcNow); }
            finally { Busy=false; }
        }

        // Only the explicit install action reaches this path. Recheck the
        // channel so a stale cached offer cannot authorize a withdrawn build.
        internal async Task<byte[]> Download(WindowsRelease chosen) {
            if(Busy || chosen==null || chosen!=Offer) throw new InvalidOperationException();
            Busy=true;
            try {
                Accept(Encoding.ASCII.GetString(await fetch(Feed,1024)),DateTime.UtcNow);
                if(Offer==null || Offer.Version!=chosen.Version || Offer.Digest!=chosen.Digest)
                    throw new InvalidDataException("The published version changed.");
                var bytes=await fetch(chosen.Url,16*1024*1024);
                chosen.Verify(bytes);
                return bytes;
            } finally { Busy=false; }
        }

        // Same-directory moves preserve shortcuts and keep a recoverable copy.
        internal static string Replace(string path,byte[] bytes,WindowsRelease release) {
            string token=Guid.NewGuid().ToString("N");
            string temp=path+"."+token+".new", backup=path+"."+token+".previous";
            try {
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    file.Write(bytes,0,bytes.Length);
                    file.Flush(true);
                }
                release.Verify(File.ReadAllBytes(temp));
                var identity=System.Reflection.AssemblyName.GetAssemblyName(temp);
                var v=release.Version;
                if(identity.Name!="AgenticNights" || identity.Version!=new Version(v.Major,v.Minor,Math.Max(v.Build,0),0))
                    throw new InvalidDataException("Unexpected application version.");
                File.Move(path,backup);
                try { File.Move(temp,path); }
                catch { File.Move(backup,path); throw; }
                return backup;
            } finally {
                try { File.Delete(temp); } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
        }
    }
}
