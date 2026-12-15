using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Soondot.Baseball.Simulation
{
    public sealed class RestoreResult
    {
        public readonly string Reason;
        public readonly MatchState State;
        internal RestoreResult(string reason, MatchState state = null) { Reason = reason; State = state; }
    }

    // Single synthetic match only. Not a season save or a durability boundary.
    public static partial class MatchCheckpoint
    {
        public static byte[] Export(MatchState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            var b = new StringBuilder();
            Write(b,Document(state));
            return Encoding.UTF8.GetBytes(b.ToString());
        }

        static Members Document(MatchState s)
        {
            var g = s.Game;
            var game = new Members("gameId",g.GameId,"away",Side(g.Away),"home",Side(g.Home),
                "awayField",s.AwayField,"homeField",s.HomeField,"ratings",s.Ratings.Select(Rating),
                "players",g.Players.Select(p => new Members("playerId",p.PlayerId,"teamId",p.TeamId,
                    "canPitch",p.CanPitch,"status",p.Status.ToString())),
                "inning",g.Inning,"half",g.Half,"awaySlot",g.AwaySlot,"homeSlot",g.HomeSlot,
                "awayRuns",g.AwayRuns,"homeRuns",g.HomeRuns,"outs",g.Outs,"balls",g.Balls,"strikes",g.Strikes,
                "bases",g.Bases.Select(r => r == null ? null : new Members("playerId",r.PlayerId,
                    "responsiblePitcherId",r.ResponsiblePitcherId)),
                "ended",g.Ended,"endReason",g.EndReason,"lastSeq",g.LastSeq,"pitchNo",g.PitchNo,
                "phase",s.Phase.ToString(),"approach",s.Approach,"scoringAcknowledged",s.ScoringAcknowledged,
                "fatigueAcknowledged",s.FatigueAcknowledged,"acceptedCommands",s.AcceptedCommands.Select(Input),
                "pendingCommandIds",s.AcceptedCommands.Where(c => c.EffectivePitchNo == g.PitchNo+1L).Select(c => c.CommandId),
                "rngState",new[] { Cursor(g.GameId,"match",s.Match),Cursor(g.GameId,"ai",s.Ai) },
                "events",s.Ledger.Select(e => new Members("seq",e.Seq,"type",e.Type,"payload",Payload(e))));
            return new Members("format","match-test","formatVersion",1,"engineVersion","1","rulesVersion","1",
                "games",new[] {game});
        }

        static Members Cursor(string id, string purpose, RngV1 r) => new Members(
            "scopeId",id,"purpose",purpose,"state",r.State,"position",r.Position);

        static Members Side(GameSide s) => new Members("teamId",s.TeamId,
            "roster",s.Roster.Select(p => new Members("playerId",p.PlayerId,"teamId",p.TeamId,"eligible",p.Eligible)),
            "lineup",new Members("teamId",s.Lineup.TeamId,"starterId",s.Lineup.StarterId,
                "order",s.Lineup.Order.Select(x => new Members("playerId",x.PlayerId,"position",x.Position))));

        static Members Rating(MatchRatings r) => new Members("playerId",r.PlayerId,"contact",r.Contact,
            "power",r.Power,"eye",r.Eye,"speed",r.Speed,"stuff",r.Stuff,"control",r.Control,
            "stamina",r.Stamina,"fatigue",r.Fatigue);

        static Members Input(Command c) => new Members("commandId",c.CommandId,"gameId",c.GameId,
            "expectedLastSeq",(int)c.ExpectedLastSeq,"teamId",c.TeamId,"choice",c.Choice,
            "targetId",c.TargetId,"effectivePitchNo",(int)c.EffectivePitchNo);

        static Members Payload(GameEvent e)
        {
            switch (e.Type)
            {
                case "decision":
                    var d = (Decision)e.Payload;
                    return new Members("gameId",d.GameId,"decisionId",d.DecisionId,"teamId",d.TeamId,
                        "choice",d.Choice,"effectivePitchNo",d.EffectivePitchNo);
                case "pitcherChanged":
                    var c = (PitcherChanged)e.Payload;
                    return new Members("gameId",c.GameId,"outId",c.OutId,"inId",c.InId,"effectivePitchNo",c.EffectivePitchNo);
                case "pitch":
                    var p = (PitchEvent)e.Payload;
                    return new Members("gameId",p.GameId,"pitchNo",p.PitchNo,"pitcherId",p.PitcherId,
                        "batterId",p.BatterId,"swing",p.Swing,"result",p.Result);
                case "play":
                    var a = (PlayEvent)e.Payload;
                    return new Members("gameId",a.GameId,"pitchNo",a.PitchNo,"kind",a.Kind,"fieldTo",a.FieldTo,
                        "throwTo",a.ThrowTo,"thirdOutKind",a.ThirdOutKind,"outsAdded",a.OutsAdded,"runsAdded",a.RunsAdded,
                        "moves",a.Moves.Select(m => new Members("playerId",m.PlayerId,"from",m.From,"to",m.To,"call",m.Call)));
                case "halfEnded":
                    var h = (HalfEndedEvent)e.Payload;
                    return new Members("gameId",h.GameId,"inning",h.Inning,"half",h.Half);
                case "gameEnded":
                    var end = (GameEndedEvent)e.Payload;
                    return new Members("gameId",end.GameId,"awayRuns",end.AwayRuns,"homeRuns",end.HomeRuns,"endReason",end.EndReason);
                default: throw new FormatException();
            }
        }

        public static RestoreResult Restore(byte[] bytes)
        {
            if (bytes == null) return new RestoreResult("corrupt");
            if (bytes.Length > Limit) return new RestoreResult("tooLarge");
            try
            {
                string text = new UTF8Encoding(false,true).GetString(bytes);
                var header = new Json(text).Fields(root:true);
                if (header.ContainsKey("saveVersion"))
                {
                    header["saveVersion"].Version();
                    return new RestoreResult("unsupported");
                }
                if (header["format"].JsonString() != "match-test" || header["formatVersion"].Version() != 1 ||
                    header["engineVersion"].JsonString() != "1" || header["rulesVersion"].JsonString() != "1")
                    return new RestoreResult("unsupported");
                var root = new Json(text).Fields();
                var state = Decode(root["games"].Items().Single());
                new Json(text).Check(Document(state));
                return new RestoreResult("ok",state);
            }
            catch (TooLarge) { return new RestoreResult("tooLarge"); }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is OverflowException ||
                e is KeyNotFoundException || e is InvalidOperationException)
            {
                return new RestoreResult("corrupt");
            }
        }
    }
}
