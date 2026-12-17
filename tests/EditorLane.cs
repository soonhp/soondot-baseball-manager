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
        RestartChecks();
        Interruptions();
        var half = new C1Lane();
        half.Start(Fresh(),true);
        Check(half.Current.Seq == 36 && half.Pitch(), "last pitch admission");
        half.Execute();
        half.Delivery();
        Check(half.Current.Seq == 39 && !half.Pitch(), "must reopen");
        half.Suspend();
        half.Resume();
        Check(half.Pitch(), "new input");
        half.Execute();
        half.Delivery();
        Check(half.Current.Seq == 40 && !half.Pitch(), "first only");
        half.Suspend();
        foreach (bool bottom in new[] {false,true})
            foreach (var point in new[] {"before","held","response","media","write","corrupt","different","lost-corrupt"})
                Boundary(bottom,point);
        Console.WriteLine("PASS Editor lane");
    }

    static string Fresh() => Path.GetFullPath(".utmp/" + Guid.NewGuid().ToString("N"));

    static string Files(string dir) => string.Join(":",new[] {"A","B"}.Select(name =>
        Convert.ToBase64String(File.ReadAllBytes(Path.Combine(dir,name)))));

    static void RestartChecks()
    {
        foreach (var fault in new[] {"unknown", "missing", "backup", "corrupt", "stage", "game", "locked", "media", "ok"})
        {
            string dir = Fresh();
            var source = new C1Lane();
            if (fault == "game") C1Fixture.Create(dir,"g2").Dispose();
            else if (fault != "missing")
            {
                source.Start(dir);
                Check(source.Decide("BR"),"prepare");
                source.Execute(); source.Delivery(); source.Suspend();
            }
            if (fault == "backup") File.Delete(Path.Combine(dir,"B"));
            if (fault == "corrupt") File.WriteAllBytes(Path.Combine(dir,"A"),new byte[] {0});
            if (fault == "media") File.WriteAllText(Path.Combine(dir,".media-error"),"EIO");
            int seq = fault == "stage" ? 17 : 15;
            if (fault != "unknown") File.WriteAllText(dir+".allow",seq.ToString());
            Func<string> snapshot = () => !Directory.Exists(dir) ? "absent" : string.Join(":",
                Directory.GetFiles(dir).OrderBy(x=>x).Select(x=>x+Convert.ToBase64String(File.ReadAllBytes(x))));
            var before = snapshot();
            using (var owner = fault == "locked" ? MatchStore.Open(dir) : null)
            {
                var lane = new C1Lane();
                lane.Restart(dir,seq);
                Check(!lane.Busy && lane.Submits == 0 && lane.Acks == 0 && snapshot() == before,fault);
                if (fault == "ok") Check(lane.Ready && lane.Current.Seq == 15,"open only");
                else
                {
                    lane.Resume();
                    Check(lane.Blocked && lane.Current == null && !lane.Pitch() && !lane.Decide("BR"),fault);
                    if (fault == "locked" || fault == "media")
                        Check(lane.FirstFailure.Reason == (fault == "locked" ? "busy" : "media"),fault);
                }
                lane.Suspend();
                var again = new C1Lane();
                again.Restart(dir,15);
                Check(again.Blocked && snapshot() == before,"spent admission: "+fault);
                Console.WriteLine("PASS restart "+fault);
            }
        }
    }

    static void Boundary(bool bottom,string point)
    {
        var dir = Fresh();
        var lane = new C1Lane();
        lane.Start(dir,true);
        if (bottom)
        {
            Check(lane.Pitch(),"top");
            lane.Execute(); lane.Delivery(); lane.Suspend(); lane.Resume();
        }
        var original = lane.Current;
        var request = C1Fixture.Request(original.State.Game);
        var before = Files(dir);
        int count = lane.Submits;
        Check(lane.Pitch() && !lane.Pitch() && !lane.Decide(null),"single admission");
        if (point == "different" || point == "corrupt" || point == "before")
        {
            lane.Suspend();
            if (point == "different") using (var other = MatchStore.Open(dir))
                Check(other.Submit(request).Stage == "ack","unrelated writer");
            if (point == "corrupt") File.WriteAllBytes(Path.Combine(dir,"A"),new byte[] {0});
            var frozen = Files(dir);
            lane.Resume();
            Check(lane.Submits == count && Files(dir) == frozen && lane.Current.Digest == original.Digest,"no replay");
            if (point != "before") { Check(lane.Blocked && !lane.Pitch(),point); return; }
            Check(before == frozen && lane.Pitch(),"manual only");
        }
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var store = typeof(C1Lane).GetField("store",flags).GetValue(lane);
        Func<string,int> probe = stage => point == "media" && stage == "write" ? 5 :
            stage == (point == "lost-corrupt" ? "response" : point) ? 28 : 0;
        typeof(MatchStore).GetProperty("Probe",flags).SetValue(store,probe);
        lane.Execute(); lane.Execute();
        var late = lane.Delivery;
        Check(lane.Waiting && !lane.Pitch() && lane.Current.Digest == original.Digest,"locked");
        if (point != "held") lane.Delivery();
        lane.Suspend();
        if (point == "lost-corrupt") File.WriteAllBytes(Path.Combine(dir,"B"),new byte[] {1});
        string saved = Files(dir);
        lane.Resume(); late(); lane.Suspend(); lane.Resume(); late();
        Check(lane.Submits == count+1 && Files(dir) == saved,"no retry");
        if (point == "media" || point == "write" || point == "lost-corrupt")
        {
            Check(lane.Blocked && !lane.Pitch() && lane.Current.Digest == original.Digest &&
                lane.FirstFailure.Errno == (point == "media" ? 5 : 28) &&
                (point == "lost-corrupt" ? lane.FirstFailure.Stage == "response" : saved == before),point);
            return;
        }
        var r = lane.Current;
        Check(lane.Ready && r.Generation == original.Generation+1 && r.Seq == (bottom ? 40 : 39) &&
            r.State.Game.PitchNo == request.PitchNo && r.State.Ledger.Select(e=>e.Payload).OfType<PitchEvent>()
                .Count(p=>p.PitchNo == request.PitchNo) == 1,"single pitch");
        if (point == "response") Check(lane.FirstFailure.Uncertain && lane.Acks == count,"lost ack");
        if (!bottom && point != "before")
        {
            Check(lane.Pitch(),"fresh bottom");
            lane.Execute(); late();
            Check(lane.Waiting && lane.Current == r,"old receipt");
            lane.Delivery();
            Check(lane.Current.Seq == 40,"new receipt");
        }
        lane.Suspend();
        using (var disk = MatchStore.Open(dir))
        {
            var body = MatchCheckpoint.Export(disk.Result.State);
            var bytes = Files(dir);
            var denied = disk.Submit(request);
            Check(denied.Reason == "staleSeq" && Files(dir) == bytes &&
                MatchCheckpoint.Export(denied.State).SequenceEqual(body),"stale API");
        }
    }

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
