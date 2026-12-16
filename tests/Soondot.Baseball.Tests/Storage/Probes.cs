using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Runtime.InteropServices;
using Soondot.Baseball.Storage;

internal static partial class ProgressTests
{
    [DllImport("slots")] static extern void arm(int writing);
    [DllImport("slots")] static extern int close_count();
    [DllImport("slots")] static extern int marker_count();

    static void ProbeFile(string[] args)
    {
        string path = args[1];
        if (args[0] == "restartFault")
        {
            string trace = "";
            using (var failed = MatchStore.OpenTest(path,stage => {
                if (stage == "A" || stage == "B") trace += stage;
                return stage == args[2] ? int.Parse(args[3]) : 0;
            }))
            {
                Assert(failed.Result.State == null && failed.Result.Errno == int.Parse(args[3]) &&
                    failed.Result.Stage == args[2] && failed.Recovery == null,"resume fail closed");
                Console.WriteLine(trace+" "+failed.Result.Reason);
            }
            return;
        }
        using (var store = MatchStore.Open(path))
        {
            var r = store.Result;
            if (args[0] == "compound")
            {
                Assert(r.Seq == 15,"compound fixture");
                arm(args[2] == "write" ? 1 : 0);
                var incident = Next(store,r.State);
                Console.WriteLine("{0} {1} {2} seq={3} next={4}",incident.Stage,incident.Errno,
                    incident.Reason,incident.Seq,Next(store,r.State).Reason);
                Assert(incident.State == r.State && incident.Digest == r.Digest && !incident.Uncertain,"no publication");
                store.Dispose();
                store.Dispose();
                Console.WriteLine("{0} {1} {2} closes={3} markers={4}",store.Result.Stage,store.Result.Errno,
                    store.Result.Reason,close_count(),marker_count());
                return;
            }
            if (args[0] == "inspect")
            {
                Assert((r.State != null) == (r.Reason == "ok"),"publication");
                Console.WriteLine(r.Reason+" "+r.Generation+" "+r.Seq+" "+store.Recovery?.Order);
                return;
            }
            if (args[0] == "recover")
            {
                var c = store.Recovery;
                Assert(r.State == null && c.Seq == 13 && c.Generation == 12 && c.Order == args[3],"candidate");
                Assert(store.Submit(Request(Opening())).Reason == "frozen","no automatic fallback");
                Assert(store.RecoverTo(args[2],13,c.Digest).Result.Reason == "confirmation","generation");
                Assert(store.RecoverTo(args[2],12,"wrong").Result.Reason == "confirmation","digest");
                using (var target = store.RecoverTo(args[2],12,c.Digest))
                    Console.WriteLine(target.Result.Reason+" "+target.Result.Generation+" "+target.Result.Seq);
                return;
            }
            if (args[0] == "read") { Report(r); return; }
            if (args[0] == "tie") { Report(Next(store,r.State)); return; }
            Assert(r.Seq == 13,"boundary "+r.Reason);
            if (args[0] == "overflow" || args[0] == "changed")
            {
                if (args[0] == "changed") File.WriteAllText(Path.Combine(path,"B"),"cut");
                var error = Next(store,r.State);
                Assert(error.State == r.State,"retain previous");
                Console.WriteLine(error.Reason);
                return;
            }
            if (args[0] == "race")
            {
                using (var second = MatchStore.Open(path)) Assert(second.Result.Reason == "busy","lock");
                var a = Task.Run(() => Next(store,r.State));
                var b = Task.Run(() => Next(store,r.State));
                Task.WaitAll(a,b);
                Assert((a.Result.Reason == "ok" ? b.Result : a.Result).Reason == "duplicateCommand" && store.Result.Generation == 13,"serialized");
                store.Dispose();
                Assert(Next(store,r.State).Reason == "closed","closed");
                Console.WriteLine("race ok");
                return;
            }
            if (args[0] == "kill")
            {
                Action<string> trace = stage => {
                    Console.WriteLine("{0} {1} {2} {3} {4}",args[3],Process.GetCurrentProcess().Id,stage,store.Result.Generation,store.Result.Seq);
                    Console.Out.Flush();
                    if (stage == args[2]) Thread.Sleep(Timeout.Infinite);
                };
                store.Probe = stage => { if (!stage.StartsWith(".tmp-")) trace(stage); return 0; };
                var accepted = Next(store,r.State);
                Assert(accepted.Stage == "ack","ack");
                trace("ack");
                Next(store,accepted.State);
                throw new Exception("missed barrier");
            }
            int calls = 0;
            store.Probe = stage => {
                if (stage == "pitch" || stage == "command" || stage == "published") Console.WriteLine(stage);
                if (stage != args[2]) return 0;
                calls++;
                if (args[2] == "verify" && args[3] == "0")
                    File.WriteAllBytes(Directory.GetFiles(path,".tmp-*")[0],new byte[0]);
                return int.Parse(args[3]);
            };
            var failure = Next(store,r.State);
            Assert(calls == 1 && failure.Reason == args[4] && failure.Stage == args[2] && failure.Errno == int.Parse(args[3]),
                "fault "+failure.Stage+" "+failure.Reason);
            Assert(Next(store,r.State).Reason == "frozen","failure blocks queue");
            Console.WriteLine(failure.Seq+" "+failure.Uncertain);
            store.Dispose();
            if (failure.Uncertain && failure.Reason != "media")
            {
                using (var resumed = MatchStore.Open(path,failure))
                    Assert(resumed.Result.Seq == 15 && resumed.Result.Digest == failure.AttemptDigest,"reconcile");
                using (var mismatch = MatchStore.Open(args[5],failure))
                    Assert(mismatch.Result.Reason == "mismatch" && mismatch.Result.State == null,"unexpected command history");
            }
        }
    }
}
