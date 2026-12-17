using System;
using System.IO;
using System.Linq;
using Soondot.Baseball.Simulation;
using Soondot.Baseball.Storage;

static class EditorLane
{
    static void Check(bool pass, string label)
    {
        if (!pass) throw new Exception(label);
    }

    static void Main()
    {
        var lane = new C1Lane();
        string path = Fresh();
        lane.Start(path);
        Check(lane.Current.Seq == 13 && lane.Current.Stage == "open", "real fixture");
        Check(lane.Decide("BR") && !lane.Decide("BR") && !lane.Pitch(), "single slot");
        lane.Execute();
        Check(lane.LastRequest == "c13,g1,13,B,change,BR,11", "command identity");
        Check(lane.Current.Seq == 13 && !lane.Pitch(), "delivery pending");
        lane.Delivery();
        Check(lane.Current.Seq == 15 && lane.Current.State.Game.PitcherId == "BR", "change");
        lane.Suspend();
        string saved = Files(path);
        using (var disk = MatchStore.Open(path))
            Check(disk.Submit(new Command("c13","g1",13,"B","change","BR",11)).Reason == "duplicateCommand" &&
                Files(path) == saved, "duplicate unchanged");
        lane.Resume();
        Check(lane.Pitch() && !lane.Pitch(), "one pitch");
        lane.Execute();
        lane.Delivery();
        Check(lane.Current.Seq == 17 && !lane.Pitch() && lane.Submits == 2, "stop");
        lane.Suspend();
        lane.Resume();
        Check(lane.Current.Seq == 17 && !lane.Pitch(), "reopen stop");
        lane.Suspend();
        saved = Files(path);
        using (var disk = MatchStore.Open(path))
            Check(disk.Submit(new PitchRequest("g1",15,11,"BR","A3")).Reason == "staleSeq" &&
                Files(path) == saved, "stale pitch unchanged");
        Interruptions();
        Console.WriteLine("PASS Editor lane");
    }

    static string Fresh() => Path.GetFullPath(".utmp/" + Guid.NewGuid().ToString("N"));

    static string Files(string dir) => string.Join(":",new[] {"A","B"}.Select(name =>
        Convert.ToBase64String(File.ReadAllBytes(Path.Combine(dir,name)))));

    static void Interruptions()
    {
        string dir = Fresh();
        var lane = new C1Lane();
        lane.Start(dir);
        string before = Files(dir);
        lane.Decide("BP");
        lane.Execute();
        lane.Delivery();
        Check(lane.Notice == "invalidTarget" && Files(dir) == before && !lane.Pitch(), "reject");
        lane.Decide("BR");
        lane.Suspend();
        lane.Resume();
        Check(lane.Ready && lane.Current.Seq == 13 && lane.Submits == 1, "not dispatched");
        lane.Decide("BR");
        lane.Execute();
        var oldDelivery = lane.Delivery;
        lane.Suspend();
        lane.Resume();
        Check(lane.Current.Seq == 15 && lane.Pitch(), "withheld change");
        lane.Execute();
        oldDelivery();
        Check(lane.Busy && lane.Current.Seq == 15, "late reply");
        lane.Suspend();
        lane.Resume();
        Check(lane.Current.Seq == 17 && !lane.Pitch() && lane.Submits == 3, "withheld pitch");
        lane.Suspend();

        foreach (string point in new[] {"write", "response", "media", "corrupt", "different", "keep"})
        {
            lane = new C1Lane();
            dir = Fresh();
            lane.Start(dir);
            before = Files(dir);
            if (point == "corrupt" || point == "different")
            {
                lane.Decide("BR");
                lane.Suspend();
                if (point == "corrupt") File.WriteAllBytes(Path.Combine(dir,"A"),new byte[] {1});
                else using (var other = MatchStore.Open(dir))
                    Check(other.Submit(new Command("c13","g1",13,"B","keep",null,11)).Seq == 14,"other");
                before = Files(dir);
                lane.Resume();
                Check(!lane.Ready && lane.Current.Seq == 13 && Files(dir) == before,"preserve " + point);
                Check(point != "corrupt" || lane.Recovery != null,"recovery");
                continue;
            }
            var store = typeof(C1Lane).GetField("store",System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic).GetValue(lane);
            Func<string,int> probe = stage => point == "media" && stage == "write" ? 5 : stage == point ? 28 : 0;
            typeof(MatchStore).GetProperty("Probe",System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic).SetValue(store,probe);
            lane.Decide(point == "keep" ? null : "BR");
            lane.Execute();
            lane.Delivery();
            if (point != "keep") Check(!lane.Ready && lane.Current.Seq == 13,"freeze " + point);
            lane.Suspend();
            lane.Resume();
            if (point == "keep") Check(lane.Current.Seq == 14 && lane.Current.State.AcceptedCommands.Last().TargetId == null,"keep");
            else if (point == "response") Check(lane.Current.Seq == 15 && lane.Ready,"reconciled");
            else Check(!lane.Ready && Files(dir) == before && lane.Notice.Contains(point == "media" ? "media" : "space"),point);
            lane.Suspend();
        }
    }
}
