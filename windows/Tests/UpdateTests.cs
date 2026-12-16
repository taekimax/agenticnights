using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text;

namespace AgenticNights {
    internal static class UpdateTests {
        static void Expect(bool value,string name) {
            if(!value) throw new Exception(name);
            Console.WriteLine("PASS updates "+name);
        }
        static void Reject(Action operation) {
            try { operation(); }
            catch(InvalidDataException) { return; }
            throw new Exception("Invalid input accepted");
        }
        internal static int Run() {
            string home=Path.Combine(Path.GetTempPath(),"AgenticNights-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try {
                var now=DateTime.UtcNow;
                var state=new AppUpdates(home);
                Expect(state.Automatic && state.Due(now),"automatic daily checks enabled by default");
                Expect(state.Toggle() && !new AppUpdates(home).Automatic && !state.Due(now),"persisted opt out");
                state.Accept("none",now);
                Expect(state.Offer==null && state.LastSuccess==now,"empty Windows channel and manual check while off");
                Expect(state.Toggle() && !state.Due(now.AddHours(23)) && state.Due(now.AddDays(1)),"daily deadline");
                var installed=AppUpdates.Installed;
                string next=installed.Major+"."+(installed.Minor+1);
                var bytes=File.ReadAllBytes(typeof(AppUpdates).Assembly.Location);
                string hash;
                using(var sha=SHA256.Create()) hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
                string manifest=next+" "+hash;
                state.Accept(manifest,now);
                var saved=new AppUpdates(home);
                Expect(saved.Offer!=null && saved.Offer.Url.EndsWith("/windows-v"+next+"/AgenticNights.exe") &&
                    saved.LastSuccess==now,"pending release survives restart with fixed repository asset");
                Reject(delegate { saved.Accept("<rss />",now.AddHours(1)); });
                Reject(delegate { saved.Accept("1.2 https://example.org",now); });
                Reject(delegate { saved.Accept("1.2 "+new string('X',64),now); });
                saved.Failure(now.AddDays(1));
                Expect(saved.Failed && saved.Offer!=null && saved.LastSuccess==now &&
                    !saved.Due(now.AddHours(24.5)) && saved.Due(now.AddHours(25)),"retry preserves last success and offer");
                int requests=0;
                var response=new TaskCompletionSource<byte[]>();
                var client=new AppUpdates(home,delegate(string url,int limit) {
                    requests++;
                    if(url.EndsWith("stable.txt")) return response.Task;
                    if(url!=saved.Offer.Url) throw new Exception("Unexpected download location");
                    return Task.FromResult(bytes);
                });
                var check=client.Check();
                client.Check().GetAwaiter().GetResult();
                Expect(client.Busy && requests==1,"overlapping checks coalesce without a binary download");
                response.SetResult(Encoding.ASCII.GetBytes(manifest));
                check.GetAwaiter().GetResult();
                Expect(!client.Busy && client.Offer!=null && requests==1,"discovery fetches only metadata");
                var payload=client.Download(client.Offer).GetAwaiter().GetResult();
                Expect(payload==bytes && requests==3,"explicit download rechecks the offer and verifies bytes");
                response=new TaskCompletionSource<byte[]>();
                response.SetResult(Encoding.ASCII.GetBytes("none"));
                Reject(delegate { client.Download(client.Offer).GetAwaiter().GetResult(); });
                Expect(client.Offer==null && !client.Busy && requests==4,"withdrawn release stops before download");
                saved.Offer.Verify(bytes);
                Reject(delegate { saved.Offer.Verify(new byte[]{1,2,3}); });
                string path=Path.Combine(home,"AgenticNights.exe");
                File.WriteAllText(path,"original");
                Reject(delegate { AppUpdates.Replace(path,bytes,saved.Offer); });
                Expect(File.ReadAllText(path)=="original","mismatched version cannot replace the original");
                var same=installed.ToString(3)+" "+hash;
                var release=WindowsRelease.Parse(same,new Version(0,0,0,0));
                string backup=AppUpdates.Replace(path,bytes,release);
                Expect(File.ReadAllText(backup)=="original" && File.ReadAllBytes(path).Length==bytes.Length,
                    "verified scratch replacement retains backup without launching");
                state.Accept(same,now);
                Expect(state.Offer==null && WindowsRelease.Parse("0.1 "+hash,installed)==null,"no repeat offer or downgrade");
                return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex);return 71;}
            finally { Directory.Delete(home,true); }
        }
    }
}
