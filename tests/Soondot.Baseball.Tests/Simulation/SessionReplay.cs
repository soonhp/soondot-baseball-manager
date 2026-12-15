using System;
using System.Linq;
using Soondot.Baseball.Simulation;
using M = Soondot.Baseball.Simulation.MatchSession;

internal static partial class ProgressTests
{
    static MatchState Decide(MatchState s, string choice, string target = null)
    {
        var c = Choose(s,choice,target);
        var step = M.Step(s,c);
        var n = step.State;
        Assert(M.Validate(s,c) == "ok" && step.Reason == "ok" && n != s && n.Game != s.Game &&
            n.Match == s.Match && n.Ai == s.Ai && n.Game.Bases == s.Game.Bases &&
            n.Game.PitchNo == s.Game.PitchNo && n.Game.Balls == s.Game.Balls && n.Game.Strikes == s.Game.Strikes &&
            n.Game.Outs == s.Game.Outs && n.Game.AwayRuns == s.Game.AwayRuns && n.Game.HomeRuns == s.Game.HomeRuns &&
            n.Game.AwaySlot == s.Game.AwaySlot && n.Game.HomeSlot == s.Game.HomeSlot && n.AcceptedCommands.Last() == c &&
            n.AcceptedCommands.Count == s.AcceptedCommands.Count+1 && step.Events.Count == (target == null ? 1 : 2),choice);
        var payload = (Decision)step.Events[0].Payload;
        Assert(payload.Choice == choice && payload.DecisionId == c.CommandId && payload.TeamId == c.TeamId &&
            payload.EffectivePitchNo == c.EffectivePitchNo && step.Events[0].Seq == s.Game.LastSeq+1,"decision");
        if (target != null)
        {
            var swap = (PitcherChanged)step.Events[1].Payload;
            Assert(swap.InId == target && swap.OutId == s.Game.PitcherId && swap.EffectivePitchNo == c.EffectivePitchNo &&
                n.Game.Players.Single(x => x.PlayerId == swap.OutId).Status == Participation.Removed,"change");
        }
        return n;
    }

    static MatchState StopAt(string seed, int count)
    {
        var series = Enumerable.Repeat(69,count).Concat(new[] {70}).ToArray();
        var s = Begin(seed,series,new[] {70});
        series[0] = 100;
        while (s.Game.PitchNo < count) s = ThrowOne(s);
        Assert(s.Phase == MatchPhase.Offense && s.Game.PitcherId == "BP",seed);
        return s;
    }

    static void Combined()
    {
        var s = StopAt("p125",6);
        Assert(s.Game.Bases[1] != null && M.Warnings(s,null) == (MatchWarning.ScoringPosition|MatchWarning.Fatigue),"combined");
        var d = Decide(s,"aggressive");
        var keep = ThrowOne(Decide(d,"keep"));
        var changed = ThrowOne(Decide(d,"change","BR"));
        // Location 4988, offer 9819: only the starter gets a called strike.
        Assert(keep.Game.LastSeq == s.Game.LastSeq+3 && keep.Game.PitcherId == "BP" && keep.Game.Strikes == 1 &&
            changed.Game.LastSeq == s.Game.LastSeq+4 && changed.Game.PitcherId == "BR" && changed.Game.Balls == 1 &&
            changed.Approach == "aggressive" && Same(keep.Match,changed.Match) && keep.Phase == MatchPhase.Pitch &&
            changed.Phase == MatchPhase.Pitch && M.Warnings(changed,null) == MatchWarning.None,"one stop, two arms");

        var fresh = Begin("p60",new[] {70},new[] {70,69,70});
        var a = Decide(Decide(fresh,"aggressive"),"change","BR");
        var b = Decide(Decide(fresh,"careful"),"change","BR");
        var fast = ThrowOne(a);
        var slow = ThrowOne(b);
        Assert(((PitchEvent)fast.Ledger[3].Payload).Swing && !((PitchEvent)slow.Ledger[3].Payload).Swing &&
            slow.Game.Balls == 1 && !slow.FatigueAcknowledged.Contains("BR"),"approach and fatigue reset");
        var again = ThrowOne(slow);
        Assert(M.Warnings(again,null).HasFlag(MatchWarning.Fatigue) && again.Phase == MatchPhase.Offense &&
            Decide(again,"aggressive").Approach == "aggressive","70 after recovery");
    }

    static MatchState Finish(MatchState s, GameState beforeWalk)
    {
        bool returned = false, reentry = false, inherited = false, current = false;
        var first = beforeWalk.Bases[0].PlayerId;
        var batter = beforeWalk.BatterId;
        bool occupied = false;
        while (!s.Game.Ended)
        {
            var g = s.Game;
            Assert(g.PitchNo < 2000,"session cap");
            bool scoring = g.Bases[1] != null || g.Bases[2] != null;
            Assert((s.Phase == MatchPhase.Offense) == (scoring && !occupied),"scoring edge only");
            occupied = scoring;
            if (g.Inning > 1 && g.Half == "top")
            {
                returned = true;
                Assert(g.PitcherId == "BR" && !M.Warnings(s,null).HasFlag(MatchWarning.Fatigue),"return");
            }
            if (s.Phase == MatchPhase.Offense)
            {
                Assert(M.Warnings(s,null) == MatchWarning.ScoringPosition,"scoring rearmed");
                s = Decide(s,"careful");
                if (g.Half == "top")
                {
                    RejectCommand(s,Choose(s,"change","BP"),"reentryDenied");
                    if (returned) reentry = true;
                }
                s = Decide(s,"keep");
            }
            var n = ThrowOne(s);
            foreach (var play in n.Ledger.Skip(s.Game.LastSeq).Select(e => e.Payload).OfType<PlayEvent>())
            {

                if (g.Inning != 1 || g.Half != "top") continue;
                foreach (var m in play.Moves.Where(x => x.To == 4 && x.Call == "safe").Take(play.RunsAdded))
                {
                    string owner = m.From == 0 ? g.PitcherId : g.Bases[m.From-1].ResponsiblePitcherId;
                    if (m.PlayerId == first && owner == "BP") inherited = true;
                    if (m.PlayerId == batter && owner == "BR") current = true;
                }
            }
            s = n;
        }
        Assert(inherited && current && returned && reentry && M.Warnings(s,"BR") == MatchWarning.None &&
            s.Phase == MatchPhase.Ended && s.Game.LastSeq == s.Ledger.Count &&
            s.Ledger.Select((e,i) => e.Seq == i+1).All(x => x),"scores, round trip, sequence");
        var plays = s.Ledger.Select(x => x.Payload).OfType<PlayEvent>();
        Assert(plays.Sum(p => p.RunsAdded) == s.Game.AwayRuns+s.Game.HomeRuns &&
            plays.Sum(p => p.OutsAdded) == (s.Game.EndReason == "walkOff" ? 51+s.Game.Outs :
            s.Game.EndReason == "homeAheadAfterTop" ? 51 : 54),"ledger totals");
        RejectPitch(s,Request(s),"gameEnded");
        RejectCommand(s,Choose(s,"keep"),"gameEnded");
        return s;
    }

    // Fake queue: publication is the only handoff to the pitch consumer.
    sealed class MemoryQueue
    {
        public MatchState Published;
        public bool Stopped;
        public int Requests;
        public void Save(MatchStep candidate, bool success)
        {
            Stopped = !success || candidate.Reason != "ok";
            if (!Stopped) Published = candidate.State;
        }
        public void Advance()
        {
            if (Stopped) return;
            Requests++;
            Published = ThrowOne(Published);
        }
    }

    static void ResumeWalk()
    {
        var d = Decide(StopAt("p2023",10),"aggressive");
        var g = d.Game;
        Assert(g.Balls == 3 && g.Strikes == 1 && g.Bases[0].ResponsiblePitcherId == "BP","before walk");
        var candidate = M.Step(d,Choose(d,"change","BR"));
        var queue = new MemoryQueue { Published = d };
        queue.Save(candidate,false);
        queue.Advance();
        Assert(queue.Published == d && queue.Requests == 0 && g.PitcherId == "BP" && d.Phase == MatchPhase.Defense,"failed save");
        queue.Save(candidate,true);
        var saved = queue.Published;
        Assert(saved.Game.LastSeq == g.LastSeq+2 && saved.Ledger.Last().Type == "pitcherChanged" &&
            saved.Game.PitchNo == 10 && saved.Approach == "aggressive" && saved.Match == d.Match,"whole checkpoint");
        var resumed = new MemoryQueue { Published = saved };
        resumed.Advance();
        var after = resumed.Published;
        var input = new PitchInput("g1",saved.Game.LastSeq,11,"BR",g.BatterId,50,50,50,50,50,50,1,50,70,"aggressive");
        var oracle = PitchResolver.Step(saved.Game,d.Match,input);
        var tail = after.Ledger.Skip(saved.Game.LastSeq).Select(e => e.Payload).ToArray();
        Assert(resumed.Requests == 1 && Same(oracle.State,after.Game) && Same(oracle.Match,after.Match) &&
            Same(oracle.Events.Cast<object>().ToArray(),tail) && ((PitchEvent)tail[0]).PitcherId == "BR" &&
            ((PlayEvent)tail[1]).Kind == "walk" && after.Game.Bases[1] == g.Bases[0] &&
            after.Game.Bases[0].ResponsiblePitcherId == "BR" && after.Approach == "careful","walk responsibility");
        RejectPitch(after,Request(saved),"staleSeq");
        var end = Finish(after,g);
        var control = Decide(Decide(StopAt("p2023",10),"aggressive"),"change","BR");
        Assert(Same(saved,control),"checkpoint state and ledger");
        var continuous = Finish(control,control.Game);
        Assert(Same(end,continuous) && Same(after.Ledger.ToArray(),end.Ledger.Take(after.Ledger.Count).ToArray()) &&
            end.Ledger.Count(e => e.Payload is PitchEvent && ((PitchEvent)e.Payload).PitchNo == 11) == 1,"full replay");
        Console.WriteLine("Synthetic resume p2023: pitches={0}, events={1}, score={2}-{3}, position={4}",
            end.Game.PitchNo,end.Game.LastSeq,end.Game.AwayRuns,end.Game.HomeRuns,end.Match.Position);
    }
}
