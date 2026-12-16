using System;
using System.Collections.Generic;
using System.Linq;

namespace Soondot.Baseball.Simulation
{
    public static partial class GameProgress
    {
        public static string Validate(GameState state, ResolvedPitch pitch)
        {
            GameStep ignored;
            return Project(state, pitch, out ignored);
        }

        public static GameStep Step(GameState state, ResolvedPitch pitch)
        {
            GameStep step;
            return Project(state, pitch, out step) == "ok" ? step : new GameStep(state, new ProgressEvent[0]);
        }

        static bool ValidPitch(ResolvedPitch p)
        {
            if (p == null || !Id.Valid(p.GameId) || !Id.Valid(p.PitcherId) || !Id.Valid(p.BatterId) ||
                p.ExpectedLastSeq < 0 || p.ExpectedLastSeq > int.MaxValue || p.PitchNo < 1 || p.PitchNo > int.MaxValue ||
                (p.Result == "inPlay") != (p.BattedPlay != null)) return false;
            switch (p.Result)
            {
                case "ball": case "calledStrike": case "hbp": return !p.Swing;
                case "miss": case "foul": case "inPlay": return p.Swing;
                default: return false;
            }
        }

        internal static string CheckTurn(GameState s, string gameId, long seq, long pitchNo,
            string pitcher, string batter, bool pendingDecision = false)
        {
            if (gameId != s.GameId) return "wrongGame";
            if (seq != s.LastSeq) return "staleSeq";
            if (s.Ended) return "gameEnded";
            if (pendingDecision) return "wrongPhase";
            if (pitchNo != (long)s.PitchNo+1 || pitcher != s.PitcherId || batter != s.BatterId)
                return "wrongPitch";
            return "ok";
        }

        internal static string Project(GameState s, ResolvedPitch p, out GameStep step)
        {
            step = null;
            if (s == null || !ValidPitch(p)) return "invalidPitch";
            string reason = CheckTurn(s,p.GameId,p.ExpectedLastSeq,p.PitchNo,p.PitcherId,p.BatterId);
            if (reason != "ok") return reason;
            var next = s.Copy();
            next.PitchNo = (int)p.PitchNo;
            var play = CountPitch(next, p);
            if (p.BattedPlay != null && !ValidPlay(s, play)) return "invalidPlay";
            if (p.BattedPlay != null && s.Inning == 9 && s.Half == "bottom")
            {
                play = LimitWalkOff(s, play);
                if (play == null || (play != p.BattedPlay && !ValidPlay(s, play))) return "invalidPlay";
            }
            try
            {
                var events = new List<ProgressEvent> { new PitchEvent(next, p) };
                if (play != null) Apply(next, play, events);
                step = new GameStep(next, events);
                return "ok";
            }
            catch (OverflowException) { return "overflow"; }
        }

        static BattedPlay CountPitch(GameState n, ResolvedPitch p)
        {
            switch (p.Result)
            {
                case "inPlay": return p.BattedPlay;
                case "foul": n.Strikes = Math.Min(n.Strikes+1, 2); return null;
                case "miss": case "calledStrike":
                    if (++n.Strikes < 3) return null;
                    return new BattedPlay("strikeout", null, null,
                        new[] { new Move(p.BatterId, 0, 1, "out") }, n.Outs == 2 ? "beforeFirst" : null);
                case "ball": if (++n.Balls < 4) return null; break;
            }
            var forced = new List<Move> { new Move(p.BatterId, 0, 1, "safe") };
            for (int i=0; i<3 && n.Bases[i] != null; i++)
                forced.Add(new Move(n.Bases[i].PlayerId, i+1, i+2, "safe"));
            forced.Reverse();
            return new BattedPlay(p.Result == "ball" ? "walk" : "hbp", null, null, forced, null);
        }

        // Keep the winning call, not later tags or extra runs. Complete only
        // required advances for runners without a call at that instant.
        internal static BattedPlay LimitWalkOff(GameState n, BattedPlay play)
        {
            if (play.Kind == "homeRun" || play.ThirdOutKind == "force" ||
                play.ThirdOutKind == "beforeFirst") return play;
            int deficit = n.AwayRuns - n.HomeRuns;
            int outs = n.Outs;
            var credited = new List<Move>();
            foreach (var m in play.Moves)
            {
                credited.Add(m);
                if (m.Call == "out" && ++outs == 3) return play;
                if (m.Call != "safe" || m.To != 4 || --deficit >= 0) continue;

                // Reserve space for every live lead runner, even when the
                // batter's destination was supplied before the winning run.
                int limit = 3;
                for (int i = 3; i >= 0; i--)
                {
                    if (i > 0 && n.Bases[i-1] == null) continue;
                    int index = credited.FindIndex(x => x.From == i);
                    if (index >= 0)
                    {
                        var x = credited[index];
                        if (x.Call == "out" || x.To == 4) continue;
                        limit = Math.Min(limit, x.To);
                        if (limit < x.To) credited[index] = new Move(x.PlayerId, i, limit, "safe");
                    }
                    limit--;
                }
                int last = 0;
                for (int i = 0; i <= 3; i++)
                {
                    var call = credited.FirstOrDefault(x => x.From == i);
                    if (call != null)
                    {
                        if (call.Call == "safe" && call.To < 4) last = call.To;
                        continue;
                    }
                    if (i > 0 && n.Bases[i-1] == null) continue;
                    last = Math.Max(i, last+1);
                    if (last > i)
                    {
                        // A missing mandatory advance cannot be inferred from an out.
                        if (play.Moves.Any(x => x.From == i && x.Call == "out")) return null;
                        credited.Add(new Move(i == 0 ? n.BatterId : n.Bases[i-1].PlayerId, i, last, "safe"));
                    }
                }
                string kind = play.Kind;
                if (kind == "double" || kind == "triple")
                {
                    int to = credited.Single(x => x.From == 0).To;
                    kind = to == 1 ? "single" : to == 2 ? "double" : "triple";
                }
                return new BattedPlay(kind, play.FieldTo, play.ThrowTo, credited, null);
            }
            return play;
        }

        static void Apply(GameState n, BattedPlay play, List<ProgressEvent> events)
        {
            var bases = n.Bases.ToArray();
            int outs = 0, runs = 0;
            foreach (var m in play.Moves) if (m.From > 0) bases[m.From-1] = null;
            foreach (var m in play.Moves)
            {
                if (m.Call == "out") outs++;
                else if (m.To == 4)
                {
                    if (n.Outs+outs < 3 && play.ThirdOutKind != "force" && play.ThirdOutKind != "beforeFirst") runs++;
                }
                else bases[m.To-1] = m.From == 0 ? new Runner(m.PlayerId, n.PitcherId) : n.Bases[m.From-1];
            }
            n.Bases = new SnapshotList<Runner>(bases);
            events.Add(new PlayEvent(n, play, outs, runs));
            n.Balls = n.Strikes = 0;
            if (n.Half == "top")
            {
                n.AwaySlot = n.AwaySlot%9+1;
                n.AwayRuns = checked(n.AwayRuns+runs);
            }
            else
            {
                n.HomeSlot = n.HomeSlot%9+1;
                n.HomeRuns = checked(n.HomeRuns+runs);
            }
            bool third = n.Outs+outs == 3;
            if (n.Inning == 9)
            {
                if (n.Half == "bottom")
                {
                    if (n.HomeRuns > n.AwayRuns) n.EndReason = "walkOff";
                    else if (third) n.EndReason = n.HomeRuns == n.AwayRuns ? "draw" : "regulation";
                }
                else if (third && n.HomeRuns > n.AwayRuns) n.EndReason = "homeAheadAfterTop";
            }
            if (!third) n.Outs += outs;
            if (n.Ended) events.Add(new GameEndedEvent(n));
            else if (third)
            {
                events.Add(new HalfEndedEvent(n));
                n.Outs = 0;
                n.Bases = new SnapshotList<Runner>(new Runner[3]);
                if (n.Half == "bottom") n.Inning++;
                n.Half = n.Half == "top" ? "bottom" : "top";
            }
        }
    }
}
