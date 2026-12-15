using System;
using System.Linq;
using Soondot.Baseball.Simulation;
using M = Soondot.Baseball.Simulation.MatchSession;

internal static partial class ProgressTests
{
    // Synthetic snapshots indexed by completed pitches, not a fatigue model.
    static MatchState Begin(string seed, int[] starter, int[] relief, RngV1 cursor = null)
    {
        var g = Fresh();
        var ratings = g.Away.Roster.Concat(g.Home.Roster).Select(p =>
            new MatchRatings(p.PlayerId,50,50,50,50,50,p.PlayerId == "BR" ? 1 : 100,50,
                p.PlayerId == "BP" ? starter : p.PlayerId == "BR" ? relief : new[] {0}));
        return M.Start(g, cursor ?? RngV1.Create(seed,"g1","match"), RngV1.Create(seed,"g1","ai"), ratings,50,50);
    }

    static Command Choose(MatchState s, string choice, string target = null)
    {
        var g = s.Game;
        bool away = (g.Half == "top") == (choice == "aggressive" || choice == "careful");
        return new Command("c"+g.LastSeq,g.GameId,g.LastSeq,away ? "A" : "B",choice,target,g.PitchNo+1);
    }

    static PitchRequest Request(MatchState s)
    {
        var g = s.Game;
        return new PitchRequest(g.GameId,g.LastSeq,g.PitchNo+1,g.PitcherId,g.BatterId);
    }

    static MatchState ThrowOne(MatchState s)
    {
        var q = Request(s);
        var step = M.StepPitch(s,q);
        Assert(M.ValidatePitch(s,q) == "ok" && step.Reason == "ok" && step.State.Ai == s.Ai &&
            step.State.Game.PitchNo == q.PitchNo && step.Events[0].Seq == q.ExpectedLastSeq+1 &&
            ((PitchEvent)step.Events[0].Payload).PitcherId == q.PitcherId,"one pitch");
        return step.State;
    }

    public static void SessionTests()
    {
        int before = checks;
        var s = Begin("test",new[] {70},new[] {70});
        Assert(s.Phase == MatchPhase.Offense && M.Warnings(s,null) == MatchWarning.Fatigue,"opening warning");
        var d = M.Step(s,Choose(s,"aggressive")).State;
        Assert(d.Phase == MatchPhase.Defense && M.Warnings(d,"BR").HasFlag(MatchWarning.Candidate),"candidate");
        var change = M.Step(d,Choose(d,"change","BR"));
        var next = change.State;
        Assert(change.Reason == "ok" && change.Events.Count == 2 && next.Game.LastSeq == 3 &&
            next.Game.PitcherId == "BR" && d.Game.PitcherId == "BP" && next.Game.Home.Lineup.StarterId == "BP" &&
            next.Approach == "aggressive" && next.Phase == MatchPhase.Pitch && next.Match == s.Match &&
            next.Ai == s.Ai && next.AcceptedCommands.Count == 2,"atomic switch");
        Assert(M.ValidatePitch(d,Request(d)) == "wrongPhase" && ThrowOne(next).Match.Position == "0000000000000005","pitch gate");
        SessionRefusals();
        Combined();
        ResumeWalk();
        Console.WriteLine("PASS {0} synthetic session checks",checks-before);
    }
}
