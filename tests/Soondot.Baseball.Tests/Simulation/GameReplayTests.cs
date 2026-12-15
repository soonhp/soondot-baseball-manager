using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Soondot.Baseball.Simulation;

internal static partial class ProgressTests
{
    // Include nested move lists and auto-property backing fields in replay comparisons.
    static bool Same(object a, object b)
    {
        if (a == null || b == null) return a == b;
        var t = a.GetType();
        if (t != b.GetType()) return false;
        if (a is string || t.IsValueType) return a.Equals(b);
        if (a is IEnumerable)
        {
            var left = ((IEnumerable)a).Cast<object>().ToArray();
            var right = ((IEnumerable)b).Cast<object>().ToArray();
            return left.Length == right.Length && left.Zip(right, Same).All(x => x);
        }
        return t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            .All(f => Same(f.GetValue(a), f.GetValue(b)));
    }

    static BattedPlay Homer(GameState s)
    {
        var moves = new List<Move>();
        for (int i=3; i>=0; i--)
            if (i == 0 || s.Bases[i-1] != null) moves.Add(Safe(s,i,4));
        return Play("homeRun",null,moves.ToArray());
    }

    static int games, pitches, events;
    static void Game(string script, string end, int away, int home)
    {
        var s = Start();
        var replay = Start();
        int seq = 0, half = 0, outs = 0, pitch = 0;
        var scores = new int[2];
        var pa = new int[2];
        bool finished = false;
        while (!finished && pitch < 200)
        {
            int team = half%2;
            Assert(s.Inning == half/2+1 && s.Half == (team == 0 ? "top" : "bottom") &&
                s.BatterId == (team == 0 ? "A" : "B") + (pa[team]%9+1), "order");
            BattedPlay play = null;
            string result = "inPlay";
            if (pitch == 0) result = "ball";
            else if (pitch == 1 || pitch == 2) result = "miss";
            else if (pitch == 3) result = "calledStrike";
            else if ((half == 1 && script == "skip" && scores[1] == 0) ||
                     (half == 16 && (script == "away" || script == "rally") && scores[0] == 0))
                play = Homer(s);
            else if (half == 17 && end == "walkOff")
            {
                if (s.Bases[2] == null || script == "push") result = "hbp";
                else if (script == "slam") play = Homer(s);
                else if (script == "early") play = Play("double",null,Safe(s,0,2),Safe(s,3,4),Safe(s,2,4),Safe(s,1,3));
                else play = Play("double",null,Safe(s,3,4),Safe(s,2,4),Safe(s,1,3),Safe(s,0,2));
            }
            else play = Play("out",outs == 2 ? "beforeFirst" : null,Out(s));

            var input = Pitch(s,result,play);
            var step = Send(s,result,play);
            var other = GameProgress.Step(replay,input);
            Assert(Same(step,other), "replay " + script + " pitch " + pitch);
            replay = other.State;
            var n = step.State;
            foreach (var e in step.Events)
            {
                Assert(!finished && e.GameId == "g" && e.Seq == ++seq, "sequence");
                if (e is PitchEvent)
                {
                    var p = (PitchEvent)e;
                    Assert(p.PitchNo == ++pitch && p.Result == result && p.Swing == input.Swing &&
                        p.BatterId == s.BatterId && p.PitcherId == (team == 0 ? "BP" : "AP"), "pitch payload");
                }
                else if (e is PlayEvent)
                {
                    var x = (PlayEvent)e;
                    int runs = x.Moves.Count(m => m.To == 4 && m.Call == "safe");
                    int added = x.Moves.Count(m => m.Call == "out");
                    Assert(x.RunsAdded == runs && x.OutsAdded == added && x.PitchNo == pitch, "ledger");
                    scores[team] += runs;
                    outs += added;
                    pa[team]++;
                }
                else if (e is HalfEndedEvent)
                {
                    var x = (HalfEndedEvent)e;
                    Assert(outs == 3 && x.Inning == s.Inning && x.Half == s.Half && n.Bases.All(r => r == null) &&
                        n.Balls == 0 && n.Strikes == 0 && !n.Ended, "change");
                    half++;
                    outs = 0;
                }
                else
                {
                    var x = (GameEndedEvent)e;
                    Assert(x.AwayRuns == away && x.HomeRuns == home && x.EndReason == end &&
                        half == (end == "homeAheadAfterTop" ? 16 : 17) && (end == "walkOff" || outs == 3) &&
                        n.Ended && n.EndReason == end && n.Outs == s.Outs, "final " + script);
                    finished = true;
                }
            }
            Assert(n.HomeRuns == scores[1] && n.AwayRuns == scores[0] && n.LastSeq == seq && n.PitchNo == pitch &&
                n.AwaySlot == pa[0]%9+1 && n.HomeSlot == pa[1]%9+1 && (finished || n.Outs == outs), "totals");
            s = n;
        }
        Assert(finished, "did not finish " + script);
        Reject(s, Pitch(s,"ball"), "gameEnded");
        Reject(s, new ResolvedPitch("g",s.LastSeq-1,1,"X","Y",false,"ball"), "staleSeq");
        games++;
        pitches += pitch;
        events += seq;
        Console.WriteLine("Synthetic {0}: {1} {2}-{3}, pitches={4}, events={5}", script,end,away,home,pitch,seq);
    }

    static void Endings()
    {
        Game("skip","homeAheadAfterTop",0,1);
        Game("tie","draw",0,0);
        Game("away","regulation",1,0);
        Game("ordinary","walkOff",0,1);
        Game("early","walkOff",0,1);
        Game("rally","walkOff",1,2);
        Game("slam","walkOff",0,4);
        Game("push","walkOff",0,1);
        Console.WriteLine("PASS {0} synthetic games, {1} pitches, {2} events replayed", games,pitches,events);
    }
}
