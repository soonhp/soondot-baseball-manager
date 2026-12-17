#if UNITY_EDITOR_OSX
using System;
using System.IO;
using System.Linq;
using Soondot.Baseball.Simulation;
using Soondot.Baseball.Storage;

// One new synthetic game per Play session. Never seed on resume.
static class C1Fixture
{
    static GameSide Side(string team)
    {
        var order = "C 1B 2B 3B SS LF CF RF DH".Split(' ')
            .Select((pos,i) => new Slot(team + (i+1), pos)).ToArray();
        var roster = order.Select(x => new RosterEntry(team,x.PlayerId,x.Position,"P"))
            .Concat(new[] { new RosterEntry(team,team+"P","P"), new RosterEntry(team,team+"R","P") });
        return new GameSide(team,roster,new Lineup(team,team+"P",order));
    }

    public static MatchStore Create(string path, string id = "g1")
    {
        Directory.CreateDirectory(path);
        var g = GameProgress.Start(id,Side("A"),Side("B")).State;
        var starter = Enumerable.Repeat(69,10).Concat(new[] {70}).ToArray();
        var ratings = g.Players.Select(p => new MatchRatings(p.PlayerId,50,50,50,50,50,
            p.PlayerId == "BR" ? 1 : 100,50,
            p.PlayerId == "BP" ? starter : p.PlayerId == "BR" ? new[] {70} : new[] {0}));
        return MatchStore.Create(path, MatchSession.Start(g,RngV1.Create("p2023",id,"match"),
            RngV1.Create("p2023",id,"ai"),ratings,50,50));
    }

    public static PitchRequest Request(GameState g) =>
        new PitchRequest(g.GameId,g.LastSeq,g.PitchNo+1,g.PitcherId,g.BatterId);
}

// Single main-thread mailbox. Only input admission runs in IMGUI.
public sealed class C1Lane
{
    MatchStore store;
    string path;
    Command command;
    PitchRequest pitch;
    StoreResult reply;
    public StoreResult Current { get; private set; }
    public int Submits { get; private set; }
    public bool Busy => command != null || pitch != null;
    public bool Ready => store != null && Current != null && !Busy;
    public string Notice { get; private set; }

    public int Acks { get; private set; }
    public string DirectoryPath => path;
    public StoreResult FirstFailure { get; private set; }

    public void Start(string directory, bool half = false)
    {
        if (path != null) throw new InvalidOperationException();
        path = directory;
        store = C1Fixture.Create(path);
        var r = store.Result;
        for (int i=0; i<10 && r.Reason == "ok"; i++)
            r = store.Submit(C1Fixture.Request(r.State.Game));
        if (r.Reason == "ok") r = store.Submit(new Command("c12","g1",12,"A","aggressive",null,11));
        if (half && r.Reason == "ok" && Known(r))
        {
            r = store.Submit(new Command("c13","g1",13,"B","change","BR",11));
            while (r.Reason == "ok" && r.Seq < 36)
            {
                var g = r.State.Game;
                if (r.State.Phase == MatchPhase.Pitch) r = store.Submit(C1Fixture.Request(g));
                else if (r.State.Phase == MatchPhase.Offense || r.State.Phase == MatchPhase.Defense)
                {
                    bool offense = r.State.Phase == MatchPhase.Offense;
                    r = store.Submit(new Command("c"+g.LastSeq,g.GameId,g.LastSeq,offense ? "A" : "B",
                        offense ? "careful" : "keep",null,g.PitchNo+1));
                }
                else break;
            }
        }
        if (r.Reason != "ok" || r.Stage != "ack" || r.Seq != (half ? 36 : 13) || !Known(r))
        {
            Stop(r);
            return;
        }
        Current = r;
        Suspend();
        Resume();
    }

    // One-use test admission outside S2. The runner grants it only after
    // an acknowledged, clean exit; never retry even if Open fails.
    internal void Restart(string directory, int seq)
    {
        if (path != null) throw new InvalidOperationException();
        path = directory;
        Blocked = true;
        Notice = "Unverified restart";
        var used = path + ".used-" + seq;
        if (!File.Exists(path+".allow")) return;
        File.Move(path+".allow",used);
        if (File.ReadAllText(used) != seq.ToString() ||
            !(seq == 15 || seq == 17 || seq == 39 || seq == 40)) return;
        store = MatchStore.Open(path);
        var r = store.Result;
        if (r.Reason != "ok" || r.Stage != "open" || r.Seq != seq || !Known(r) ||
            r.State.Game.GameId != "g1" || !PairMatches(r)) { Stop(r); return; }
        Current = r;
        Blocked = false;
        Notice = "Verified on disk";
    }

    // S2 permits a single surviving slot. These four fixtures require both
    // validated slots in their original positions, including the predecessor.
    bool PairMatches(StoreResult r)
    {
        int prior = r.Seq == 15 ? 13 : r.Seq == 17 ? 15 : r.Seq == 39 ? 36 : 39;
        foreach (string name in new[] {"A","B"})
        {
            bool active = (r.Generation % 2 == 1) == (name == "A");
            var file = Path.Combine(path,name);
            if (!File.Exists(file)) return false;
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 40) return false;
            var digest = BitConverter.ToString(bytes,bytes.Length-32).Replace("-","").ToLowerInvariant();
            if (!Known(active ? r.Seq : prior,active ? r.Generation : r.Generation-1,digest)) return false;
        }
        return true;
    }

    public bool Decide(string target)
    {
        if (!Ready || Current.State.Phase != MatchPhase.Defense || Current.Seq != 13) return false;
        var g = Current.State.Game;
        command = new Command("c13",g.GameId,g.LastSeq,g.Fielding.TeamId,
            target == null ? "keep" : "change",target,g.PitchNo+1);
        return true;
    }

    public bool Pitch()
    {
        if (!Ready || Current.State.Phase != MatchPhase.Pitch ||
            !(Current.Seq == 15 || Current.Seq == 36 || Current.Seq == 39 && Current.Stage == "open")) return false;
        pitch = C1Fixture.Request(Current.State.Game);
        return true;
    }

    public string FixtureId => Path.GetFileName(path);
    public string LastRequest { get; private set; }

    public void Execute()
    {
        if (store == null || !Busy || reply != null) return;
        LastRequest = command != null
            ? string.Join(",",command.CommandId,command.GameId,command.ExpectedLastSeq,command.TeamId,
                command.Choice,command.TargetId ?? "null",command.EffectivePitchNo)
            : string.Join(",",pitch.GameId,pitch.ExpectedLastSeq,pitch.PitchNo,pitch.PitcherId,pitch.BatterId);
        Submits++;
        reply = command != null ? store.Submit(command) : store.Submit(pitch);
        if (reply.Reason == "ok" && reply.Stage == "ack") Acks++;
        if (reply.Reason != "ok" && reply.Stage != "engine" && FirstFailure == null) FirstFailure = reply;
    }

    // S2 digests from the fixed synthetic replay cover the entire history,
    // including both RNGs and the ledger prefix. Not a general save reader.
    static bool Known(StoreResult r) => Known(r.Seq,r.Generation,r.Digest);
    static bool Known(int seq, ulong generation, string digest)
    {
        switch (seq)
        {
            case 13: return generation == 12 && digest == "59ac3fb4b2f58649a1e9a39b5078b067afccaeb6dde3ef9b25258bac5fd1fc9d";
            case 14: return generation == 13 && digest == "36e5dad7bb7c493404491138ef1f347ce37083c79c536ee69258e75115569a85";
            case 15: return generation == 13 && digest == "cb3d6b2a18289cdaafbc175010a36bd0cf875ac6d5da76230d50f134c4b8f28e";
            case 17: return generation == 14 && digest == "a49b6f5d7c0de2895e52eb3795b4b18c9e11f44d6a99b1253465972cfd2a4e42";
            case 36: return generation == 29 && digest == "64b975e320e3469e49073b0de74fff387a2993a44fe9f356200e4d9b73eac8e6";
            case 39: return generation == 30 && digest == "8aa8708bc8fab52d97095fb42ce214671a283a667a8e0dd7c6fc968656d89225";
            case 40: return generation == 31 && digest == "636b672098c8794a5815d34459ad471452688dc97e28a60b56f288769a880964";
            default: return false;
        }
    }

    bool Original(StoreResult r) => r.Generation == Current.Generation && r.Seq == Current.Seq &&
        r.Digest == Current.Digest && r.State.Game.GameId == Current.State.Game.GameId;

    bool Applied(StoreResult r)
    {
        if (!Busy || !Known(r) || r.Generation != Current.Generation+1) return false;
        var s = r.State;
        if (pitch != null)
        {
            var p = s.Ledger[Current.Seq].Payload as PitchEvent;
            bool batch = Current.Seq == 15 && r.Seq == 17 && s.Ledger.Last().Payload is PlayEvent ||
                Current.Seq == 36 && r.Seq == 39 && s.Ledger[37].Payload is PlayEvent &&
                s.Ledger.Last().Payload is HalfEndedEvent || Current.Seq == 39 && r.Seq == 40;
            return batch && pitch.ExpectedLastSeq == Current.Seq && p != null &&
                p.GameId == pitch.GameId && p.PitchNo == pitch.PitchNo && p.BatterId == pitch.BatterId &&
                p.PitcherId == pitch.PitcherId && s.Game.PitchNo == pitch.PitchNo;
        }
        var c = s.AcceptedCommands.Last();
        var d = s.Ledger[Current.Seq].Payload as Decision;
        var change = s.Ledger.Last().Payload as PitcherChanged;
        return c.CommandId == command.CommandId && c.GameId == command.GameId &&
            c.ExpectedLastSeq == command.ExpectedLastSeq && c.TeamId == command.TeamId &&
            c.Choice == command.Choice && c.TargetId == command.TargetId &&
            c.EffectivePitchNo == command.EffectivePitchNo && d != null && d.DecisionId == c.CommandId &&
            (c.Choice == "keep" ? r.Seq == 14 : r.Seq == 15 && change != null &&
             change.OutId == Current.State.Game.PitcherId && change.InId == c.TargetId);
    }

    public RecoveryInfo Recovery { get; private set; }
    public bool Blocked { get; private set; }
    public bool Waiting => store != null && reply != null;
    public bool Interrupted => store == null && Busy;

    void Stop(StoreResult r)
    {
        Blocked = true;
        Notice = r.Reason == "ok" ? "State mismatch" : r.Reason + " / " + r.Stage + " / " + r.Errno;
        Recovery = store.Recovery;
        if (r.Reason != "ok" && FirstFailure == null) FirstFailure = r;
        Close();
    }

    void Clear()
    {
        reply = null;
        command = null;
        pitch = null;
    }

    // Bind a delayed callback to both the open handle and the specific receipt.
    public Action Delivery
    {
        get
        {
            var session = store;
            var receipt = reply;
            return () => {
                if (session == store && receipt == reply && Waiting) Deliver();
            };
        }
    }

    void Deliver()
    {
        if (reply.Stage == "engine" && Original(reply)) Notice = reply.Reason;
        else if (reply.Reason == "ok" && reply.Stage == "ack" && Applied(reply))
        {
            Current = reply;
            Notice = "Saved";
        }
        else { Suspend(); return; }
        Clear();
    }

    void Close()
    {
        var handle = store;
        store = null;
        var before = handle.Result;
        handle.Dispose();
        if (before != handle.Result)
        {
            var failure = handle.Result;
            if (FirstFailure == null) FirstFailure = failure;
            Blocked = true;
            Notice = failure.Reason + " / " + failure.Stage + " / " + failure.Errno;
        }
    }

    public void Suspend()
    {
        if (store == null) return;
        if (reply != null && reply.Stage != "engine" && reply.Reason != "ok")
        {
            if (!reply.Uncertain || reply.Reason == "media") { Stop(reply); return; }
            Notice = "Save interrupted";
        }
        Close();
    }

    public void Resume()
    {
        if (Blocked || store != null || Current == null) return;
        store = reply != null && reply.Uncertain ? MatchStore.Open(path,reply) : MatchStore.Open(path);
        var r = store.Result;
        if (r.Reason != "ok" || r.Stage != "open") { Stop(r); return; }
        bool ack = reply != null && reply.Reason == "ok" && reply.Stage == "ack";
        if (Original(r) && !ack) Notice = Busy ? "Not applied - select again" : "Ready";
        else if (Applied(r) && (ack && r.Digest == reply.Digest || reply != null && reply.Uncertain))
            Notice = "Verified on disk";
        else { Stop(r); return; }
        Current = r;
        Clear();
    }
}
#endif
