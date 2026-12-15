using System;
using System.Linq;
using Soondot.Baseball.Simulation;

internal static partial class ProgressTests
{
    static Move Safe(GameState s, int from, int to)
    {
        return new Move(from == 0 ? s.BatterId : s.Bases[from-1].PlayerId, from, to, "safe");
    }

    static Move Out(GameState s, int from = 0, int to = 1)
    {
        return new Move(Safe(s, from, to).PlayerId, from, to, "out");
    }

    static BattedPlay Play(string kind, string third, params Move[] moves)
    {
        return new BattedPlay(kind, "LF", null, moves, third);
    }

    static GameState Retire(GameState s)
    {
        return Send(s, "inPlay", Play("out", s.Outs == 2 ? "beforeFirst" : null, Out(s))).State;
    }

    static void RetirementOrder()
    {
        var s = Send(Start(),"hbp").State;
        var lead = Out(s,1,2);
        var triple = Safe(s,0,3);
        var home = Out(s,0,4);
        Reject(s,Pitch(s,"inPlay",Play("triple",null,triple,lead)),"invalidPlay");
        Reject(s,Pitch(s,"inPlay",Play("out",null,home,lead)),"invalidPlay");

        var hit = Send(s,"inPlay",Play("triple",null,lead,triple)).State;
        Assert(hit.Outs == 1 && hit.Bases[2].PlayerId == s.BatterId, "triple after retirement");
        var pair = Send(s,"inPlay",Play("out",null,lead,home)).State;
        Assert(pair.Outs == 2 && pair.Bases.All(r => r == null), "home tag after retirement");
        var tag = Send(s,"inPlay",Play("out",null,Out(s,0,2),Safe(s,1,2))).State;
        Assert(tag.Outs == 1 && tag.Bases[1] == s.Bases[0], "tag at same bag");

        var two = Send(s,"hbp").State;
        var first = Safe(two,0,1);
        var trailing = Out(two,1,4);
        var ahead = Out(two,2,3);
        Reject(two,Pitch(two,"inPlay",Play("single",null,trailing,first,ahead)),"invalidPlay");
        var legal = Send(two,"inPlay",Play("single",null,ahead,first,trailing)).State;
        Assert(legal.Outs == 2 && legal.Bases[0].PlayerId == two.BatterId, "runner follows earlier out");
    }

    static void OrderedCalls()
    {
        var one = Send(Start(), "hbp").State;
        Reject(one, Pitch(one,"inPlay",Play("out",null,Out(one,0,3))), "invalidPlay");
        var two = Send(one,"hbp").State;
        var bypass = new BattedPlay("single","CF",null,new[] { Out(two,1,4), Safe(two,0,1) },null);
        Reject(two, Pitch(two,"inPlay",bypass), "invalidPlay");
        var advance = Play("single",null,Safe(two,2,4),Out(two,1,4),Safe(two,0,1));
        var next = Send(two,"inPlay",advance).State;
        Assert(next.AwayRuns == 1 && next.Outs == 1 && next.Bases[0].PlayerId == two.BatterId,
            "lead runner scores before tag");

        var s = Start();
        for (int i=0; i<51; i++) s = Retire(s);
        s = Send(s,"inPlay",Play("triple",null,Safe(s,0,3))).State;
        var score = Safe(s,3,4);
        Reject(s, Pitch(s,"inPlay",Play("sacFly",null,score,Out(s))), "invalidPlay");
        var fly = Play("sacFly",null,Out(s),score);
        var win = Send(s,"inPlay",fly);
        var record = (PlayEvent)win.Events[1];
        Assert(record.Kind == "sacFly" && Same(record.Moves,fly.Moves) && record.OutsAdded == 1 &&
            record.RunsAdded == 1 && win.State.Outs == 1 && win.State.HomeRuns == 1 &&
            win.State.Bases.All(r => r == null) && win.State.EndReason == "walkOff" &&
            win.Events[2] is GameEndedEvent && Same(win,GameProgress.Step(s,Pitch(s,"inPlay",fly))),
            "walk-off catch and run");
        // A later, unforced tag can be omitted for a hit, not for an out
        // whose only retirement would then disappear.
        var pair = Send(s,"inPlay",Play("double",null,Safe(s,0,2))).State;
        var tag = Out(pair,2,4);
        var hit = Safe(pair,0,1);
        Reject(pair, Pitch(pair,"inPlay",Play("out",null,score,tag,hit)), "invalidPlay");
        var single = Send(pair,"inPlay",Play("single",null,score,tag,hit));
        var credited = (PlayEvent)single.Events[1];
        Assert(credited.Kind == "single" && credited.OutsAdded == 0 && credited.RunsAdded == 1 &&
            credited.Moves.Count == 2 && single.State.Bases[1] == pair.Bases[1] &&
            single.State.EndReason == "walkOff", "omit unforced tag after winning run");
        var corners = Send(s,"hbp").State;
        var late = Out(corners,1,3);
        var first = Safe(corners,0,1);
        Reject(corners, Pitch(corners,"inPlay",Play("out",null,score,late,first)), "invalidPlay");
        Reject(corners, Pitch(corners,"inPlay",Play("single",null,score,late,first)), "invalidPlay");
        var early = Send(corners,"inPlay",Play("out",null,late,score,first));
        var play = (PlayEvent)early.Events[1];
        Assert(play.Kind == "out" && play.Moves[0].Call == "out" && play.OutsAdded == 1 &&
            play.RunsAdded == 1 && early.State.Outs == 1 && early.State.HomeRuns == 1 &&
            early.State.Bases[0].PlayerId == corners.BatterId, "tag before winning run");
    }

    static void Boundaries()
    {
        OrderedCalls();
        RetirementOrder();
        var s = Send(Start(), "hbp").State;
        var first = Safe(s,0,1);
        var second = Safe(s,1,2);
        foreach (var bad in new[] {
            Play("single", null, first), Play("single", null, second),
            Play("single", null, second, second, first), Play("single", null, second, first, first),
            Play("double", null, first, second), Play("out", null, first, second),
            Play("single", "tag", first, second), Play("homeRun", null, Safe(s,0,4)),
            Play("error", null, Safe(s,0,3)), Play("walk", null, first, second),
            Play("single", null, first, new Move("X",1,2,"safe")),
            Play("single", null, first, new Move("A1",2,3,"safe")),
            Play("single", null, first, new Move("A1",1,5,"safe")),
            Play("single", null, first, null), new BattedPlay("out", "DH", 1, new[]{Out(s)}, null),
            new BattedPlay("out", "SS", 5, new[]{Out(s)}, null) })
            Reject(s, Pitch(s,"inPlay",bad), "invalidPlay");
        var pair = new[] { first, second };
        var hit = Play("single", null, pair);
        pair[0] = null;
        var after = Send(s,"inPlay",hit);
        Reject(s, Pitch(s,"inPlay",Play("homeRun",null,Safe(s,0,4),Safe(s,1,4))), "invalidPlay");
        var bunt = Send(s,"inPlay",Play("sacBunt",null,Out(s),second));
        Assert(bunt.State.Outs == 1 && bunt.State.Bases[1] == s.Bases[0], "bunt");
        var error = Send(s,"inPlay",Play("error",null,first,second));
        Assert(error.State.Outs == 0 && error.State.Bases[1] == s.Bases[0], "error");
        Assert(after.State.Bases[1] == s.Bases[0] && after.State.Bases[0].PlayerId == "A2", "simultaneous");
        foreach (object list in new object[] { s.Bases, s.Home.Roster, s.Away.Lineup.Order,
            s.Away.Roster[0].Eligible, after.Events, ((PlayEvent)after.Events[1]).Moves })
            Assert(!(list is System.Collections.ICollection), "no exposed SyncRoot");
        var dp = Send(after.State,"inPlay",Play("out",null,Out(after.State,1,2),Out(after.State)));
        Assert(dp.State.Outs == 2 && dp.State.Bases[1] != null, "double play");
        var triple = Send(Start(), "inPlay", Play("triple",null,new Move("A1",0,3,"safe"))).State;
        var gap = Send(triple,"hbp").State;
        Assert(gap.Bases[2] == triple.Bases[2] && gap.Bases[1] == null, "not forced");
        var sf = Send(triple,"inPlay",Play("sacFly",null,Out(triple),Safe(triple,3,4))).State;
        Assert(sf.AwayRuns == 1 && sf.Outs == 1, "sac fly");
        s = Retire(Retire(gap));
        var score = Safe(s,3,4);
        var tag = Out(s,1,3);
        var batter = Safe(s,0,1);
        Reject(s,Pitch(s,"inPlay",Play("out",null,Out(s))),"invalidPlay");
        Reject(s,Pitch(s,"inPlay",Play("out","tag",Out(s))),"invalidPlay");
        Reject(s,Pitch(s,"inPlay",Play("out","force",tag,batter)),"invalidPlay");
        Reject(s,Pitch(s,"inPlay",Play("out","beforeFirst",tag,Out(s))),"invalidPlay");
        foreach (var play in new[] {
            Play("out","beforeFirst",score,Out(s)), Play("out","force",score,Out(s,1,2),batter),
            Play("single","tag",batter,tag,score), Play("single","tag",score,batter,tag) })
        {
            var step = Send(s,"inPlay",play);
            var n = step.State;
            int expected = play.ThirdOutKind == "tag" && play.Moves[0] == score ? 1 : 0;
            Assert(n.AwayRuns == expected && ((PlayEvent)step.Events[1]).RunsAdded == expected &&
                step.Events[2].Type == "halfEnded" && n.Half == "bottom" && n.Inning == 1 &&
                n.Outs == 0 && n.Bases.All(x=>x==null) && n.BatterId == "B1", "third out timing");
        }
    }
}
