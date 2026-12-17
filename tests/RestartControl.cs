using System;
using System.IO;
using System.Linq;
using Soondot.Baseball.Simulation;
using Soondot.Baseball.Storage;

// Independent uninterrupted store. Compare every view, not just the last ACK.
internal static partial class ProgressTests
{
    public static void CheckRestart(string root, string output, bool half)
    {
        var dir = Directory.CreateDirectory(Path.Combine(output,Guid.NewGuid().ToString("N"))).FullName;
        var log = File.ReadAllLines(Path.Combine(root,"ledger.log"));
        var pids = File.ReadAllLines(Path.Combine(root,"process.log")).Select(l=>l.Split(' ')[2]);
        Assert(pids.Distinct().Count() == 3 && log.Length == 10,"process trace");
        using (var store = MatchStore.Create(dir,Opening()))
        {
            var r = store.Result;
            var cuts = half ? new[] {36,39,40} : new[] {13,15,17};
            var requests = half ? new[] {"","g1,36,25,BR,A8","g1,39,26,AP,B1"} :
                new[] {"","c13,g1,13,B,change,BR,11","g1,15,11,BR,A3"};
            for (int i=0; i<3; i++)
            {
                while (r.Seq < cuts[i])
                {
                    r = Next(store,r.State);
                    Assert(r.Reason == "ok" && r.Stage == "ack","control");
                }
                Assert(r.Seq == cuts[i],"boundary");
                if (!half || i == 1) CheckBoundary(r.State);
                var stages = i == 0 ? new[] {"A-open"} : i == 1 ? new[] {"A-ack","B-open"} : new[] {"B-ack","C-open"};
                string state = $" gen={r.Generation} seq={r.Seq} digest={r.Digest} ";
                string rng = $" match={r.State.Match.Position} ai={r.State.Ai.Position}";
                foreach (var stage in stages)
                foreach (var side in new[] {"-left","-right"})
                {
                    string key = stage+side, path = Path.Combine(root,key);
                    string line = log.Single(l=>l.StartsWith(key+" ",StringComparison.Ordinal));
                    string request = stage.EndsWith("ack",StringComparison.Ordinal) ? requests[i] : "";
                    Assert(line.Contains(state) && line.Contains(" request="+request+" ") && line.Contains(rng),key);
                    Assert(new FileInfo(path+".png").Length > 0,key);
                    Compare(path+".s1",MatchCheckpoint.Export(r.State));
                    foreach (var name in new[] {"A","B"})
                    {
                        var expected = File.ReadAllBytes(Path.Combine(dir,name));
                        Compare(path+"."+name,expected);
                        if (i == 2) Compare(Path.Combine(root,"slots",name),expected);
                    }
                }
                Console.WriteLine(state+rng+" request="+requests[i]);
            }
        }
        Console.WriteLine("PASS "+Path.GetFileName(root)+" A/B S1 RNG requests differences=0");
    }
}

static class RestartControl
{
    static void Main(string[] args) { ProgressTests.CheckRestart(args[0],args[1],args[2] == "C2"); }
}
