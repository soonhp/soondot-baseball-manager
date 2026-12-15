using System.Linq;

namespace Soondot.Baseball.Simulation
{
    public sealed class PitchRequest
    {
        public readonly string GameId, PitcherId, BatterId;
        public readonly long ExpectedLastSeq, PitchNo;

        public PitchRequest(string gameId, long expectedLastSeq, long pitchNo, string pitcherId, string batterId)
        {
            GameId = gameId;
            ExpectedLastSeq = expectedLastSeq;
            PitchNo = pitchNo;
            PitcherId = pitcherId;
            BatterId = batterId;
        }
    }

    public static partial class MatchSession
    {
        static string Project(MatchState s, PitchRequest q, out PitchStep step)
        {
            step = null;
            if (s == null || q == null) return "invalidPitch";
            var g = s.Game;
            var b = s.For(g.BatterId);
            var p = s.For(g.PitcherId);
            var input = new PitchInput(q.GameId,q.ExpectedLastSeq,q.PitchNo,q.PitcherId,q.BatterId,
                b.Contact,b.Power,b.Eye,b.Speed,g.Fielding == g.Home ? s.HomeField : s.AwayField,
                p.Stuff,p.Control,p.Stamina,p.At(g.PitchNo),s.Approach);
            return PitchResolver.Project(g,s.Match,input,out step,s.Phase != MatchPhase.Pitch);
        }

        public static string ValidatePitch(MatchState s, PitchRequest q)
        {
            PitchStep ignored;
            return Project(s,q,out ignored);
        }

        public static MatchStep StepPitch(MatchState s, PitchRequest q)
        {
            PitchStep step;
            string reason = Project(s,q,out step);
            if (reason != "ok") return new MatchStep(s,reason);
            var n = s.Copy();
            n.Game = step.State;
            n.Match = step.Match;
            if (step.Events.Any(e => e is PlayEvent)) n.Approach = "careful";
            Prepare(n);
            return new MatchStep(n,"ok",step.Events.Select(e => new GameEvent(e.Seq,e.Type,e)));
        }
    }
}
