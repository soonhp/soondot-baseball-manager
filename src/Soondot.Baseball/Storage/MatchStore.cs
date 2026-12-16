using System;
using System.Linq;
using Soondot.Baseball.Simulation;

namespace Soondot.Baseball.Storage
{
    public sealed class StoreResult
    {
        public readonly string Reason, Stage, Digest;
        public readonly int Errno, Seq;
        public readonly ulong Generation;
        public readonly MatchState State;
        public readonly bool Uncertain;
        public readonly string AttemptDigest;
        public readonly ulong AttemptGeneration;
        internal readonly Slot Attempt;

        internal StoreResult(Slot current,string reason,string stage,int errno = 0,Slot attempt = null)
        {
            Reason = reason; Stage = stage; Errno = errno;
            State = current?.State; Generation = current?.Generation ?? 0;
            Digest = current?.Digest; Seq = State?.Game.LastSeq ?? 0;
            Attempt = attempt; Uncertain = attempt != null;
            AttemptGeneration = attempt?.Generation ?? 0; AttemptDigest = attempt?.Digest;
        }
    }

    public sealed class RecoveryInfo
    {
        public readonly string Digest, Order;
        public readonly int Seq;
        public readonly ulong Generation, DamagedGeneration;
        internal RecoveryInfo(Slot good,Slot bad)
        {
            Generation = good.Generation; DamagedGeneration = bad.Generation;
            Digest = good.Digest; Seq = good.State.Game.LastSeq;
            Order = bad.Generation == 0 ? "unknown" : bad.Generation == Generation ? "equal" :
                bad.Generation > Generation ? "damagedNewer" : "damagedOlder";
        }
    }

    // One synchronous lane per locked directory. Result is the last completed response.
    public sealed class MatchStore : IDisposable
    {
        readonly object gate = new object();
        readonly Files files = new Files();
        Slot active, previous, candidate, attempted;
        volatile bool closing;
        bool frozen;
        volatile StoreResult result;
        public StoreResult Result => result;
        public RecoveryInfo Recovery { get; private set; }
        internal Func<string,int> Probe { set { files.Probe = value; } }

        MatchStore() { }
        public static MatchStore Open(string path) { return Open(path,null); }
        public static MatchStore Open(string path,StoreResult pending)
        { return Start(path,null,0,pending); }
        internal static MatchStore OpenTest(string path,Func<string,int> probe)
        { return Start(path,null,0,null,probe); }
        public static MatchStore Create(string path,MatchState state)
        { return Start(path,state,1,null); }

        static MatchStore Start(string path,MatchState initial,ulong generation,StoreResult pending,Func<string,int> probe = null)
        {
            var store = new MatchStore { Probe = probe };
            try
            {
                store.Run(() => {
                    store.files.Acquire(path);
                    store.Load(initial,generation,pending);
                });
            }
            finally { if (store.frozen && store.Recovery == null) store.Dispose(); }
            return store;
        }

        void Load(MatchState initial,ulong generation,StoreResult pending)
        {
            Slot a = null, b = null;
            Failure error = null;
            try { a = files.Read("A"); } catch (Failure e) { error = e; }
            try { b = files.Read("B"); } catch (Failure e) { if (error == null || e.Reason == "media") error = e; }
            if (error != null) throw error;
            if (a.Reason == "missing" && b.Reason == "missing")
            {
                if (generation == 0) throw new Failure("select","missing");
                if (initial == null) throw new Failure("create","invalid");
                if (generation > 1) files.RequireEmpty();
                Commit(initial,generation);
                return;
            }
            if (generation != 0) throw new Failure("create","occupied");
            if (a.State == null && b.State == null) throw new Failure("select","corrupt");
            if (a.State != null && b.State != null && a.Generation == b.Generation && !a.Raw.SequenceEqual(b.Raw))
                throw new Failure("select","conflict");
            var good = b.State == null || (a.State != null && a.Generation >= b.Generation) ? a : b;
            var other = good == a ? b : a;
            if (pending != null) Reconcile(pending,good);
            if (other.Reason == "corrupt")
            {
                candidate = good;
                Recovery = new RecoveryInfo(good,other);
                throw new Failure("select","confirmationRequired");
            }
            var selected = files.Read(good.Name,true);
            if (selected.State == null || !good.Raw.SequenceEqual(selected.Raw)) throw new Failure("resume","changed");
            files.SyncParent();
            active = selected;
            previous = other;
            result = new StoreResult(active,"ok","open");
        }

        static void Reconcile(StoreResult pending,Slot good)
        {
            if (pending.Reason == "media" || !pending.Uncertain) throw new Failure("resume","blocked");
            // Raw bytes cover the complete ordered command history as well as both cursors.
            if (good.Generation == pending.AttemptGeneration && good.Digest == pending.AttemptDigest &&
                good.Raw.SequenceEqual(pending.Attempt.Raw)) return;
            if (good.Generation == pending.Generation && good.Digest == pending.Digest &&
                MatchCheckpoint.Export(good.State).SequenceEqual(MatchCheckpoint.Export(pending.State))) return;
            throw new Failure("resume","mismatch");
        }

        public MatchStore RecoverTo(string newPath,ulong confirmedGeneration,string confirmedDigest)
        {
            lock (gate)
            {
                if (closing || candidate == null || confirmedGeneration != candidate.Generation || confirmedDigest != candidate.Digest)
                    return Deny("confirmation");
                ulong max = Math.Max(candidate.Generation,Recovery.DamagedGeneration);
                if (max == ulong.MaxValue) return Deny("overflow");
                return Start(newPath,candidate.State,max+1,null);
            }
        }

        static MatchStore Deny(string reason)
        {
            return new MatchStore { closing = true, result = new StoreResult(null,reason,"recover") };
        }

        void Commit(MatchState state,ulong generation)
        {
            string name = active?.Name == "A" ? "B" : "A";
            var raw = Slot.Pack(generation,MatchCheckpoint.Export(state));
            attempted = new Slot(name,raw);
            if (attempted.State == null) throw new Failure("export","invalid");
            files.Install(name,raw,active,previous);
            previous = active;
            active = attempted;
            result = new StoreResult(active,"ok","published");
            files.Point("published");
            files.Point("response");
            result = new StoreResult(active,"ok","ack");
            files.Uncertain = false;
            attempted = null;
        }

        public StoreResult Submit(Command command) => SubmitStep(s => MatchSession.Step(s,command),"command");
        public StoreResult Submit(PitchRequest request) => SubmitStep(s => MatchSession.StepPitch(s,request),"pitch");

        StoreResult SubmitStep(Func<MatchState,MatchStep> step,string kind)
        {
            lock (gate)
            {
                if (closing || frozen) return new StoreResult(active,closing ? "closed" : "frozen","queue");
                return Run(() => {
                    files.Point(kind);
                    var next = step(active.State);
                    if (next.Reason != "ok") { result = new StoreResult(active,next.Reason,"engine"); return; }
                    if (active.Generation == ulong.MaxValue) throw new Failure("generation","overflow");
                    Commit(next.State,active.Generation+1);
                });
            }
        }

        StoreResult Run(Action action)
        {
            try { action(); }
            catch (Failure e)
            {
                frozen = true;
                if (result?.Reason == "media") return result; // Dispose after a hard stop
                var cause = files.FirstMedia ?? e;
                result = new StoreResult(active,cause.Reason,cause.Stage,cause.Errno,files.Uncertain ? attempted : null);
                try { files.Quarantine(); }
                catch (Failure) { /* Best effort only. Keep the original media incident. */ }
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException)
            {
                frozen = true;
                result = new StoreResult(active,"syncUnsupported","binding",0,files.Uncertain ? attempted : null);
            }
            catch { frozen = true; throw; }
            return result;
        }

        public void Dispose()
        {
            closing = true;
            lock (gate) Run(files.Release);
        }
    }
}
