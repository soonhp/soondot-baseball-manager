using System;
using System.Collections.Generic;
using System.Linq;

namespace Soondot.Baseball.Simulation
{
    // Steps produce candidates. The single caller queue publishes a candidate
    // only after saving the whole snapshot, before requesting another step.
    public static partial class MatchSession
    {
        public static MatchState Start(GameState game, RngV1 match, RngV1 ai,
            IEnumerable<MatchRatings> ratings, int awayField, int homeField)
        {
            var data = new SnapshotList<MatchRatings>(ratings);
            if (game == null || game.LastSeq != 0 || match == null || ai == null ||
                awayField < 1 || awayField > 100 || homeField < 1 || homeField > 100 ||
                data.Count != game.Players.Count || data.Any(x => x == null) ||
                game.Players.Any(p => !data.Any(x => x.PlayerId == p.PlayerId)))
                throw new ArgumentException("Expected new game and complete synthetic inputs");
            var s = new MatchState { Game = game, Match = match, Ai = ai, Ratings = data,
                AwayField = awayField, HomeField = homeField };
            Prepare(s);
            return s;
        }

        static void Prepare(MatchState s)
        {
            if (s.Game.Ended) { s.Phase = MatchPhase.Ended; return; }
            if (!s.Scoring) s.ScoringAcknowledged = false;
            s.FatigueAcknowledged = new SnapshotList<string>(s.FatigueAcknowledged.Where(s.Tired));
            s.Phase = Warnings(s,null) == MatchWarning.None ? MatchPhase.Pitch : MatchPhase.Offense;
        }

        public static MatchWarning Warnings(MatchState s, string targetId)
        {
            if (s == null || s.Game.Ended) return MatchWarning.None;
            var g = s.Game;
            var result = MatchWarning.None;
            if (s.Scoring && !s.ScoringAcknowledged) result |= MatchWarning.ScoringPosition;
            if (s.Tired(g.PitcherId) && !s.FatigueAcknowledged.Contains(g.PitcherId)) result |= MatchWarning.Fatigue;
            if (s.Phase == MatchPhase.Defense && g.Players.Any(p => p.PlayerId == targetId &&
                p.TeamId == g.Fielding.TeamId && p.Status == Participation.Bench && p.CanPitch) && s.Tired(targetId))
                result |= MatchWarning.Candidate;
            return result;
        }

        static bool BattingChoice(Command c) => c != null && (c.Choice == "careful" || c.Choice == "aggressive");

        static DefenseState View(MatchState s, bool offense)
        {
            var g = s.Game;
            return new DefenseState(g.GameId, (offense ? g.Batting : g.Fielding).TeamId,
                g.LastSeq,g.PitchNo,g.Ended,s.Phase == MatchPhase.Defense,g.Outs,g.Balls,g.Strikes,
                g.Bases,g.Players,s.AcceptedCommands,s.Match,s.Ai);
        }

        public static string Validate(MatchState s, Command c)
        {
            if (s == null) return "invalidCommand";
            return BattingChoice(c) ? Defense.Check(View(s,true),c,true,s.Phase == MatchPhase.Offense) :
                Defense.Validate(View(s,false),c);
        }

        public static MatchStep Step(MatchState s, Command c)
        {
            string reason = Validate(s,c);
            if (reason != "ok") return new MatchStep(s,reason);
            var n = s.Copy();
            n.Game = s.Game.Copy();
            if (BattingChoice(c))
            {
                n.Approach = c.Choice;
                n.AcceptedCommands = new SnapshotList<Command>(s.AcceptedCommands.Concat(new[] {c}));
                n.Phase = MatchPhase.Defense;
                return new MatchStep(n,"ok",new[] {new GameEvent(++n.Game.LastSeq,"decision",new Decision(c))});
            }

            var step = Defense.Step(View(s,false),c);
            n.Game.LastSeq = step.State.LastSeq;
            if (c.Choice == "change") n.Game.Players = step.State.Players;
            n.AcceptedCommands = step.State.AcceptedCommands;
            // Submitting change also confirms the candidate warning at this stop.
            n.ScoringAcknowledged = n.Scoring;
            n.FatigueAcknowledged = new SnapshotList<string>(s.FatigueAcknowledged.Union(
                new[] {s.Game.PitcherId,n.Game.PitcherId}.Where(n.Tired)));
            n.Phase = MatchPhase.Pitch;
            return new MatchStep(n,"ok",step.Events);
        }
    }
}
