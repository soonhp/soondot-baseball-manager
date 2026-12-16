using System;
using System.Collections.Generic;
using System.Linq;

namespace Soondot.Baseball.Simulation
{
    public static partial class MatchCheckpoint
    {
        static GameSide ReadSide(Json node)
        {
            var team = node.Fields();
            var lineup = team["lineup"].Fields();
            var roster = team["roster"].Items().Select(x => x.Fields()).Select(p =>
                new RosterEntry(p["teamId"].Str(),p["playerId"].Str(),p["eligible"].Items().Take(11).Select(v => v.Str()).ToArray()));
            var order = lineup["order"].Items().Take(10).Select(x => x.Fields()).Select(p =>
                new Slot(p["playerId"].Str(),p["position"].Str()));
            return new GameSide(team["teamId"].Str(),roster,
                new Lineup(lineup["teamId"].Str(),lineup["starterId"].Str(),order));
        }

        static MatchRatings ReadRating(Json node)
        {
            var x = node.Fields();
            return new MatchRatings(x["playerId"].Str(),x["contact"].Num(),x["power"].Num(),x["eye"].Num(),
                x["speed"].Num(),x["stuff"].Num(),x["control"].Num(),x["stamina"].Num(),
                x["fatigue"].Items().Select(v => v.Num()).ToArray());
        }

        static Command ReadCommand(Json node)
        {
            var x = node.Fields();
            return new Command(x["commandId"].Str(),x["gameId"].Str(),x["expectedLastSeq"].Num(),
                x["teamId"].Str(),x["choice"].Str(),x["targetId"].Optional(),x["effectivePitchNo"].Num());
        }

        static RngV1 ReadCursor(Json node)
        {
            var x = node.Fields();
            return RngV1.Restore(x["state"].Str(),x["position"].Str());
        }

        static MatchState Decode(Json node)
        {
            var data = node.Fields();
            string id = data["gameId"].Str();
            var away = ReadSide(data["away"]);
            var home = ReadSide(data["home"]);
            var ids = new HashSet<string>();
            Require(Id.Valid(id) && away.TeamId != home.TeamId && away.Valid(ids) && home.Valid(ids));
            var streams = data["rngState"].Items().Take(3).ToArray();
            Require(streams.Length == 2);
            var s = new MatchState {
                Game = new GameState(id,away,home), Match = ReadCursor(streams[0]), Ai = ReadCursor(streams[1]),
                AwayField = data["awayField"].Num(), HomeField = data["homeField"].Num(),
                Ratings = new SnapshotList<MatchRatings>(data["ratings"].Items().Select(ReadRating))
            };
            Require(s.AwayField >= 1 && s.AwayField <= 100 && s.HomeField >= 1 && s.HomeField <= 100 &&
                s.Ratings.Count == ids.Count && s.Ratings.All(r => ids.Remove(r.PlayerId)));
            Audit(s,data["events"],data["acceptedCommands"]);
            // Arbitrary initial cursors and rejected raw draws are legal. This
            // lower bound is not a substitute for restoring the actual cursor.
            Require(Convert.ToUInt64(s.Match.Position,16) >= 5UL*(ulong)s.Game.PitchNo);
            return s;
        }

        // Fold recorded facts into private scratch state. Never submit commands,
        // resolve random pitches or append a step to a saved ledger. Document.Check
        // requires exact equality to every resulting bundle and final field.
        static void Audit(MatchState s, Json events, Json inputs)
        {
            var ledger = new List<GameEvent>();
            var accepted = new List<Command>();
            var unique = new HashSet<string>();
            s.Phase = MatchSession.Warnings(s,null) == MatchWarning.None ? MatchPhase.Pitch : MatchPhase.Offense;
            using (var commands = inputs.Items().GetEnumerator())
            using (var rows = events.Items().GetEnumerator())
            {
                while (rows.MoveNext())
                {
                    var row = rows.Current.Fields();
                    Require(!s.Game.Ended && row["seq"].Num() == ledger.Count+1);
                    if (row["type"].Str() == "decision")
                    {
                        Require(commands.MoveNext());
                        var c = ReadCommand(commands.Current);
                        Require(unique.Add(c.CommandId) && MatchSession.Validate(s,c) == "ok");
                        accepted.Add(c);
                        AuditDecision(s,c,ledger);
                        if (c.Choice == "change") Require(rows.MoveNext());
                    }
                    else
                    {
                        Require(row["type"].Str() == "pitch" && s.Phase == MatchPhase.Pitch);
                        AuditPitch(s,row["payload"],rows,ledger);
                    }
                    Require(ledger.Count == s.Game.LastSeq);
                }
                Require(!commands.MoveNext());
            }
            s.AcceptedCommands = new SnapshotList<Command>(accepted);
            s.Ledger = new SnapshotList<GameEvent>(ledger);
        }

        static void AuditDecision(MatchState s, Command c, List<GameEvent> ledger)
        {
            var g = s.Game;
            ledger.Add(new GameEvent(++g.LastSeq,"decision",new Decision(c)));
            if (s.Phase == MatchPhase.Offense)
            {
                s.Phase = MatchPhase.Defense;
                s.Approach = c.Choice;
                return;
            }
            string outgoing = g.PitcherId;
            if (c.Choice == "change")
            {
                var swap = new PitcherChanged(c,outgoing);
                ledger.Add(new GameEvent(++g.LastSeq,"pitcherChanged",swap));
                g.Players = new SnapshotList<Player>(g.Players.Select(p => Defense.Substitute(p,swap)));
            }
            s.ScoringAcknowledged = s.Scoring;
            s.FatigueAcknowledged = new SnapshotList<string>(s.FatigueAcknowledged.Union(
                new[] {outgoing,g.PitcherId}.Where(s.Tired)));
            s.Phase = MatchPhase.Pitch;
        }

        // General baseball validation also accepts plays this synthetic resolver
        // cannot produce. Compare against its finite set of fair-ball shapes,
        // including extra-base hits shortened to singles on a walk-off.
        static IEnumerable<BattedPlay> Shapes(GameState g)
        {
            yield return PitchResolver.FieldOut(g,false);
            yield return PitchResolver.FieldOut(g,true);
            yield return PitchResolver.Reach(g,"error",1,false);
            yield return PitchResolver.Reach(g,"homeRun",4,false);
            yield return PitchResolver.Reach(g,"triple",3,false);
            foreach (bool extra in new[] {false,true})
            {
                yield return PitchResolver.Reach(g,"single",1,extra);
                yield return PitchResolver.Reach(g,"double",2,extra);
            }
        }

        static bool Matches(GameState g, BattedPlay expected, BattedPlay saved)
        {
            if (g.Inning == 9 && g.Half == "bottom") expected = GameProgress.LimitWalkOff(g,expected);
            return expected != null && expected.Kind == saved.Kind && expected.FieldTo == saved.FieldTo &&
                expected.ThrowTo == saved.ThrowTo && expected.ThirdOutKind == saved.ThirdOutKind &&
                expected.Moves.Count == saved.Moves.Count && expected.Moves.Zip(saved.Moves,(a,b) =>
                    a.PlayerId == b.PlayerId && a.From == b.From && a.To == b.To && a.Call == b.Call).All(x => x);
        }

        static void AuditPitch(MatchState s, Json payload, IEnumerator<Json> rows, List<GameEvent> ledger)
        {
            var p = payload.Fields();
            string result = p["result"].Str();
            BattedPlay play = null;
            if (result == "inPlay")
            {
                Require(rows.MoveNext());
                var a = rows.Current.Fields()["payload"].Fields();
                var moves = a["moves"].Items().Take(5).Select(x => x.Fields()).Select(m =>
                    new Move(m["playerId"].Str(),m["from"].Num(),m["to"].Num(),m["call"].Str()));
                play = new BattedPlay(a["kind"].Str(),a["fieldTo"].Optional(),a["throwTo"].OptionalNumber(),
                    moves,a["thirdOutKind"].Optional());
                Require(Shapes(s.Game).Any(x => Matches(s.Game,x,play)));
            }
            var pitch = new ResolvedPitch(p["gameId"].Str(),s.Game.LastSeq,p["pitchNo"].Num(),
                p["pitcherId"].Str(),p["batterId"].Str(),p["swing"].Bool(),result,play);
            GameStep projection;
            Require(GameProgress.Project(s.Game,pitch,out projection) == "ok");
            // The fair-ball play row was already read above.
            for (int i = play == null ? 1 : 2; i < projection.Events.Count; i++) Require(rows.MoveNext());
            foreach (var e in projection.Events) ledger.Add(new GameEvent(e.Seq,e.Type,e));
            s.Game = projection.State;
            if (projection.Events.Count > 1) s.Approach = "careful";
            if (s.Game.Ended) { s.Phase = MatchPhase.Ended; return; }
            if (!s.Scoring) s.ScoringAcknowledged = false;
            s.FatigueAcknowledged = new SnapshotList<string>(s.FatigueAcknowledged.Where(s.Tired));
            s.Phase = MatchSession.Warnings(s,null) == MatchWarning.None ? MatchPhase.Pitch : MatchPhase.Offense;
        }
    }
}
