using System;
using System.Linq;
using Soondot.Baseball.Simulation;

// Synthetic rosters and scripted outcomes only.
internal static partial class ProgressTests
{
    static int checks;
    static void Assert(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        checks++;
    }

    static GameSide Side(string team, string defect = null)
    {
        var order = "C 1B 2B 3B SS LF CF RF DH".Split(' ')
            .Select((pos,i) => new Slot(team + (i+1), pos)).ToArray();
        var roster = order.Select(x => new RosterEntry(team, x.PlayerId, x.Position, "P"))
            .Concat(new[] { new RosterEntry(team, team+"P", "P"), new RosterEntry(team, team+"R", "P") }).ToArray();
        switch (defect)
        {
            case "duplicate": order[1] = order[0]; break;
            case "position": order[0] = new Slot(team+"1", "DH"); break;
            case "hole": order[0] = null; break;
            case "foreign": roster[0] = new RosterEntry("X", team+"1", "C"); break;
            case "catcher": roster[0] = new RosterEntry(team, team+"1", "SS"); break;
            case "pitcher": roster[9] = new RosterEntry(team, team+"P", "SS"); break;
            case "shared": roster[10] = new RosterEntry(team, "B1", "P"); break;
            case "short": order = order.Take(8).ToArray(); break;
        }
        var side = new GameSide(team, roster, new Lineup(team, team+(defect == "twoWay" ? "1" : "P"), order));
        order[0] = null;
        roster[0] = null;
        return side;
    }

    static GameState Start()
    {
        var result = GameProgress.Start("g", Side("A"), Side("B"));
        var s = result.State;
        Assert(result.Reason == "ok" && s.Inning == 1 && s.Half == "top" && s.Outs == 0 &&
            s.Balls == 0 && s.Strikes == 0 && s.Bases.All(x => x == null) && !s.Ended &&
            s.AwaySlot == 1 && s.HomeSlot == 1 && s.AwayRuns == 0 && s.HomeRuns == 0 &&
            s.BatterId == "A1" && s.PitcherId == "BP" && s.LastSeq == 0 && s.PitchNo == 0, "start");
        return s;
    }

    static ResolvedPitch Pitch(GameState s, string result, BattedPlay play = null)
    {
        return new ResolvedPitch(s.GameId, s.LastSeq, s.PitchNo+1, s.PitcherId, s.BatterId,
            result == "miss" || result == "foul" || result == "inPlay", result, play);
    }

    static GameStep Send(GameState s, string result, BattedPlay play = null)
    {
        var p = Pitch(s, result, play);
        var reason = GameProgress.Validate(s, p);
        Assert(reason == "ok", result + ": " + reason);
        var step = GameProgress.Step(s, p);
        Assert(step.State != s && step.Events[0].Type == "pitch" && step.State.PitchNo == s.PitchNo+1 &&
            step.State.LastSeq == s.LastSeq+step.Events.Count, "new state");
        return step;
    }

    static void Reject(GameState s, ResolvedPitch p, string reason)
    {
        var before = typeof(GameState).GetProperties().Select(x => x.GetValue(s)).ToArray();
        Assert(GameProgress.Validate(s, p) == reason, reason);
        var step = GameProgress.Step(s, p);
        Assert(step.State == s && step.Events.Count == 0, "atomic rejection");
        Assert(before.SequenceEqual(typeof(GameState).GetProperties().Select(x => x.GetValue(s))), "unchanged");
    }

    static void Counts()
    {
        var s = Start();
        Reject(s, null, "invalidPitch");
        Reject(s, new ResolvedPitch("x", 1, 2, "B", "A", true, "ball"), "invalidPitch");
        Reject(s, new ResolvedPitch("x", 1, 2, "B", "A", false, "ball"), "wrongGame");
        Reject(s, new ResolvedPitch("g", 1, 2, "B", "A", false, "ball"), "staleSeq");
        Reject(s, new ResolvedPitch("g", 0, 2, "BP", "A1", false, "ball"), "wrongPitch");
        Reject(s, new ResolvedPitch("g", 0, 1, "BR", "A1", false, "ball"), "wrongPitch");
        Reject(s, new ResolvedPitch("g", 0, 1, "BP", "A2", false, "ball"), "wrongPitch");
        Reject(s, Pitch(s, "inPlay"), "invalidPitch");
        Reject(s, Pitch(s, "ball", Homer(s)), "invalidPitch");
        Reject(s, new ResolvedPitch("g", -1, 1, "BP", "A1", false, "ball"), "invalidPitch");
        Reject(s, new ResolvedPitch("g", 0, 2147483648L, "BP", "A1", false, "ball"), "invalidPitch");
        typeof(GameState).GetProperty("AwayRuns").SetValue(s, int.MaxValue);
        Reject(s, Pitch(s, "inPlay", Homer(s)), "overflow");
        s = Start();
        s = Send(s, "calledStrike").State;
        Assert(s.Strikes == 1, "called");
        s = Send(s, "foul").State;
        var foul = Send(s, "foul");
        Assert(foul.Events.Count == 1 && foul.State.Strikes == 2 && foul.State.AwaySlot == 1, "two strikes");
        var k = Send(foul.State, "miss");
        s = k.State;
        Assert(((PlayEvent)k.Events[1]).Kind == "strikeout" && s.Outs == 1 && s.Strikes == 0 && s.AwaySlot == 2, "K");
        for (int i=0; i<3; i++) s = Send(s, "hbp").State;
        for (int i=1; i<=3; i++)
        {
            s = Send(s, "ball").State;
            Assert(s.Balls == i && s.AwaySlot == 5, "ball");
        }
        var walk = Send(s, "ball");
        Assert(((PlayEvent)walk.Events[1]).Kind == "walk" && walk.State.Balls == 0 && walk.State.AwayRuns == 1 &&
            walk.State.Bases[2] == s.Bases[1] && s.Bases[1].ResponsiblePitcherId == "BP", "forced walk");
        Assert(Send(walk.State, "hbp").State.AwayRuns == 2, "forced HBP");
        typeof(GameState).GetProperty("LastSeq").SetValue(s, int.MaxValue-1);
        Reject(s, Pitch(s, "ball"), "overflow");
        Assert(Send(s, "miss").State.LastSeq == int.MaxValue, "last event");
    }

    public static void Run()
    {
        Counts();
        Boundaries();
        Endings();
        foreach (var d in "duplicate position hole foreign catcher pitcher shared short twoWay".Split(' '))
        {
            var bad = GameProgress.Start("g", Side("A", d), Side("B"));
            Assert(bad.Reason == "invalidLineup" && bad.State == null, d);
        }
        Assert(GameProgress.Start("g", Side("A"), Side("A")).State == null, "same team");
        Console.WriteLine("PASS {0} progress checks", checks);
        ResolverTests();
    }
}
