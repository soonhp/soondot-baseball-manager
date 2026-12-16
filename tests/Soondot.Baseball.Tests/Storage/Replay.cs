using System;
using System.Linq;
using System.Diagnostics;
using Soondot.Baseball.Simulation;
using Soondot.Baseball.Storage;

internal static partial class ProgressTests
{
    static StoreResult Next(MatchStore store, MatchState s)
    {
        if (s.Phase == MatchPhase.Offense)
            return store.Submit(Choose(s,s.Game.PitchNo == 10 ? "aggressive" : "careful"));
        if (s.Phase == MatchPhase.Defense)
            return store.Submit(s.Game.PitchNo == 10 ? Choose(s,"change","BR") : Choose(s,"keep"));
        return store.Submit(Request(s));
    }

    static void Report(StoreResult r)
    {
        if (r.Reason != "ok") throw new Exception(r.Reason+":"+r.Stage+":"+r.Errno);
        Console.WriteLine(r.Generation+" "+r.Seq+" "+r.Digest+" "+Body(r.State));
    }

    static void SegmentFile(string path, bool create)
    {
        using (var store = create ? MatchStore.Create(path,Opening()) : MatchStore.Open(path))
        {
            Report(store.Result);
            var s = store.Result.State;
            if (!create)
            {
                if (s.Game.LastSeq <= 17 || s.Game.LastSeq == 39 || s.Game.Ended) CheckBoundary(s);
                var before = store.Result;
                StoreResult denied = null;
                if (before.Seq == 15) denied = store.Submit(new Command("c13","g1",13,"B","change","BR",11));
                if (before.Seq == 17) denied = store.Submit(new PitchRequest("g1",15,11,"BR","A3"));
                if (s.Game.Ended) denied = store.Submit(Request(s));
                if (denied != null) Assert(denied.Digest == before.Digest && denied.State == s &&
                    denied.Reason == (s.Game.Ended ? "gameEnded" : before.Seq == 15 ? "duplicateCommand" : "staleSeq"),"unchanged rejection");
                if (s.Game.Ended) return;
            }
            do
            {
                if (s.Phase == MatchPhase.Defense && s.Game.PitchNo > 10 && s.Game.Half == "top")
                    Assert(store.Submit(Choose(s,"change","BP")).Reason == "reentryDenied","removed");
                var result = Next(store,s);
                Report(result);
                s = result.State;
            } while (!s.Game.Ended && s.Game.LastSeq != 13 && s.Game.LastSeq != 15 && s.Game.LastSeq != 17 &&
                s.Ledger.Last().Type != "halfEnded");
        }
    }

    public static void StorageTest(string[] args)
    {
        if (args[0] == "control")
        {
            var s = Opening();
            Console.WriteLine(Body(s));
            while (!s.Game.Ended) { s = AdvanceFixture(s); Console.WriteLine(Body(s)); }
            CheckBoundary(s);
        }
        else if (args[0] == "start" || args[0] == "resume") SegmentFile(args[1],args[0] == "start");
        else ProbeFile(args);
    }
}

internal static class StorageTests
{
    static void Main(string[] args) { ProgressTests.StorageTest(args); }
}
