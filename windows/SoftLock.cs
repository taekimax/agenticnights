using System;
using System.Security.Cryptography;

namespace AgenticNights {
    internal enum ConsoleState { Unknown, Away, Locked, Open }
    internal enum CoverMode { Open, Black, Prompt, Dimmed }
    // Lives on the tray thread. A new process always starts open, with a fresh idle timer.
    internal sealed class SoftLock : IDisposable {
        readonly Func<long> clock;
        readonly Action<CoverMode> render;
        readonly string path;
        byte[] salt,hash;
        internal bool StorageError { get; private set; }
        long last, earliestToggle;
        bool nativeLocked,unlockSeen;
        long pairDeadline=-1;
        internal CoverMode Mode { get; private set; }
        internal bool Active { get { return Mode==CoverMode.Black || Mode==CoverMode.Prompt; } }
        internal bool Covered { get { return Mode!=CoverMode.Open; } }
        internal bool Dimmed { get { return Mode==CoverMode.Dimmed; } }
        internal bool Configured { get { return hash!=null; } }
        internal bool OnIdle { get; private set; }
        internal SoftLock(Func<long> clock,Action<CoverMode> render,string home=null) {
            this.clock=clock; this.render=render;
            path=home==null?null:System.IO.Path.Combine(home,Preferences.CodeFile);
            bool idle;
            StorageError=!Preferences.Load(path,out salt,out hash,out idle);
            OnIdle=idle && Configured;
            last=clock();
        }
        static bool Valid(string value) {
            if(value==null || value.Length<4 || value.Length>12) return false;
            foreach(char c in value) if(c<'0' || c>'9') return false;
            return true;
        }
        static byte[] Derive(string code,byte[] salt) {
            using(var k=new Rfc2898DeriveBytes(code,salt,100000,HashAlgorithmName.SHA256))
                return k.GetBytes(32);
        }
        internal bool Setup(string code,string repeat) {
            if(Active || !Valid(code) || code!=repeat) return false;
            var newSalt=new byte[16];
            using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(newSalt);
            var newHash=Derive(code,newSalt);
            StorageError=!Preferences.Save(path,newSalt,newHash,OnIdle);
            if(StorageError) {
                Array.Clear(newHash,0,newHash.Length); Array.Clear(newSalt,0,newSalt.Length);
                return false;
            }
            ForgetVerifier();
            salt=newSalt; hash=newHash;
            last=clock(); return true;
        }
        internal bool IdleOption(bool enabled) {
            if(Active || !Configured) return false;
            StorageError=!Preferences.Save(path,salt,hash,enabled);
            if(StorageError) return false;
            OnIdle=enabled;
            last=clock(); return true;
        }
        void Transition(CoverMode mode) {
            last=clock();
            if(mode==Mode) return;
            if(Dimmed && mode==CoverMode.Open) earliestToggle=last+2500;
            Mode=mode;
            render(mode);
        }
        // Passive blackout has no code. A raw input event can precede the
        // matching tray click or hotkey, so never bounce straight back to black.
        internal void Blackout(bool available,bool toggle) {
            if(Active) { Local(); return; }
            if(Dimmed) { if(toggle) Local(); return; }
            if(available && !nativeLocked && (!toggle || clock()>=earliestToggle))
                Transition(CoverMode.Dimmed);
        }
        internal void Arm(bool available) {
            if(!Active && Configured && available && !nativeLocked) {
                pairDeadline=-1; unlockSeen=false;
                Transition(CoverMode.Black);
            }
        }
        // UI thread only. The notification comes from this session's WTS window.
        // With no notification, sample the console to catch missed events.
        internal void ObserveSession(ConsoleState state,bool? lockEvent) {
            long now=clock();
            if(state==ConsoleState.Away || now>pairDeadline) {
                pairDeadline=-1; unlockSeen=false;
            }
            if(state==ConsoleState.Away) return;
            if(Dimmed && (lockEvent==true || (lockEvent==false && state==ConsoleState.Open)))
                Transition(CoverMode.Open);
            if(state==ConsoleState.Locked) {
                nativeLocked=true;
                pairDeadline=-1; unlockSeen=false;
                // Open removes both black and prompt windows, without changing
                // the saved code or idle setting. Windows owns authentication.
                Transition(CoverMode.Open);
                return;
            }
            // Fast Hello can complete before the UI thread handles the lock.
            // Require the matching pair plus an open local console in that case.
            if(lockEvent==true && Active) {
                pairDeadline=now+5000; unlockSeen=false;
            }
            if(lockEvent==false && now<=pairDeadline) unlockSeen=true;
            if(state!=ConsoleState.Open) return;
            if(nativeLocked || unlockSeen) {
                nativeLocked=false; pairDeadline=-1; unlockSeen=false;
                Transition(CoverMode.Open);
            } else if(lockEvent==false && !Active) last=now;
        }
        internal void AfterSleep() {
            pairDeadline=-1; unlockSeen=false;
            // Only clear our own UI. Windows alone controls sign-in.
            Transition(CoverMode.Open);
        }
        internal void Local() {
            last=clock();
            if(Dimmed) Transition(CoverMode.Open);
            else if(Mode==CoverMode.Black) Transition(CoverMode.Prompt);
        }
        internal void Back() {
            if(Mode==CoverMode.Prompt) Transition(CoverMode.Black);
        }
        internal bool Submit(string code) {
            if(Mode!=CoverMode.Prompt || !Valid(code)) return false;
            var attempt=Derive(code,salt);
            int mismatch=0;
            for(int i=0;i<hash.Length;i++) mismatch|=attempt[i]^hash[i];
            Array.Clear(attempt,0,attempt.Length);
            if(mismatch!=0) return false;
            Transition(CoverMode.Open);
            return true;
        }
        internal void Tick(bool eligible,int minutes,bool autoDim=false) {
            if(Mode==CoverMode.Prompt && clock()-last>=20000) Back();
            if(Covered) return;
            if(!eligible) last=clock();
            else if(clock()-last>=Preferences.DelayMs(minutes)) {
                if(OnIdle) Arm(true);
                else if(autoDim) Blackout(true,false);
            }
        }
        internal void Abort() {
            OnIdle=false; Mode=CoverMode.Open; last=clock();
        }
        public void Dispose() { Abort(); ForgetVerifier(); }
        void ForgetVerifier() {
            if(hash!=null) Array.Clear(hash,0,hash.Length);
            if(salt!=null) Array.Clear(salt,0,salt.Length);
            hash=salt=null;
        }
    }
}