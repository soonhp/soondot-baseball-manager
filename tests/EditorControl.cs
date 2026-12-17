using System;
using System.IO;
using System.Linq;
using Soondot.Baseball.Simulation;
using Soondot.Baseball.Storage;

// Compile with Storage/Replay.cs, not the Editor fixture. Never reopen the control.
internal static partial class ProgressTests
{
    static void Compare(string path, byte[] expected)
    {
        Assert(File.ReadAllBytes(path).SequenceEqual(expected),Path.GetFileName(path));
    }

    public static void CheckEditor(string evidence, string root)
    {
        string dir = Path.GetFullPath(Path.Combine(root,Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(dir);
        var log = File.ReadAllLines(Path.Combine(evidence,"ledger.log"));
        using (var store = MatchStore.Create(dir,Opening()))
        {
            var r = store.Result;
            while (r.Seq < 36)
            {
                r = Next(store,r.State);
                Assert(r.Stage == "ack" && r.State.Game.Half == "top","seed");
            }
            for (int i=0; i<3; i++)
            {
                var prior = r;
                if (i > 0) r = Next(store,r.State);
                Assert(r.Reason == "ok" && r.Stage == "ack" && r.Seq == new[] {36,39,40}[i],"boundary");
                if (i == 1)
                {
                    CheckBoundary(r.State);
                    Assert(r.State.Ledger.Skip(prior.Seq).Select(e=>e.Type).SequenceEqual(new[] {"pitch","play","halfEnded"}) &&
                        prior.State.Game.Outs + ((PlayEvent)r.State.Ledger[37].Payload).OutsAdded == 3,"third out");
                }
                string[] stages = i == 0 ? new[] {"before","failure"} : i == 1 ?
                    new[] {"waiting0","half","resume"} : new[] {"waiting1","first","reopen"};
                foreach (string stage in stages)
                foreach (string side in new[] {"-left","-right"})
                {
                    // Waiting deliberately holds delivery after durable publication.
                    var visible = stage.StartsWith("waiting",StringComparison.Ordinal) ? prior : r;
                    var key = stage+side;
                    var path = Path.Combine(evidence,key);
                    var line = log.Single(l=>l.StartsWith(key+" ",StringComparison.Ordinal));
                    Assert(line.Contains(" gen="+visible.Generation+" seq="+visible.Seq+" digest="+visible.Digest+" "),key);
                    Assert(new FileInfo(path+".png").Length > 0,key);
                    Compare(path+".s1",MatchCheckpoint.Export(visible.State));
                    foreach (string slot in new[] {"A","B"}) Compare(path+"."+slot,File.ReadAllBytes(Path.Combine(dir,slot)));
                }
                var g = r.State.Game;
                Console.WriteLine($"{r.Generation} {r.Seq} {r.Digest} pitches={g.PitchNo} {g.PitcherId}/{g.BatterId}");
            }
        }
        Console.WriteLine("PASS "+Path.GetFileName(evidence)+" A/B + S1 differences=0");
    }
}

static class EditorControl
{
    static void Main(string[] args) { ProgressTests.CheckEditor(args[0],args[1]); }
}
