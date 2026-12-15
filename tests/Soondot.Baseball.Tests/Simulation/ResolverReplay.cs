using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Soondot.Baseball.Simulation;

internal static partial class ProgressTests
{
    // Canonical synthetic fixture: LF-delimited UTF-8, order and eligibility
    // included once, then each seed and the constant pre-pitch attributes.
    static void ResolverGames()
    {
        var inputs = new StringBuilder("g1\n");
        var start = Fresh();
        foreach (var team in new[] {start.Away,start.Home})
        {
            inputs.Append(team.TeamId + ":" + team.Lineup.StarterId + "\n");
            foreach (var slot in team.Lineup.Order) inputs.Append(slot.PlayerId + ":" + slot.Position + "\n");
            foreach (var entry in team.Roster)
                inputs.Append(entry.PlayerId + ":" + string.Join(",",entry.Eligible) + "\n");
        }
        int pitchCount = 0, eventCount = 0;
        for (int i=0; i<64; i++)
        {
            string seed = "b2_" + i.ToString("D3",CultureInfo.InvariantCulture);
            string approach = i%2 == 0 ? "careful" : "aggressive";
            var p = Input(start,approach);
            inputs.Append(seed + ":match:" + p.Approach + ":" + string.Join(",",new[] {
                p.Contact,p.Power,p.Eye,p.Speed,p.Field,p.Stuff,p.Control,p.Stamina,p.Fatigue }) + "\n");
            var end = ReplaySeed(seed,approach);
            pitchCount += end.PitchNo;
            eventCount += end.LastSeq;
        }
        using (var sha = SHA256.Create())
            Console.WriteLine("Synthetic fixture SHA256: " + BitConverter.ToString(
                sha.ComputeHash(Encoding.UTF8.GetBytes(inputs.ToString()))).Replace("-","").ToLowerInvariant());
        Console.WriteLine("PASS 64 resolved games, {0} pitches, {1} events replayed",pitchCount,eventCount);
    }

    static GameState ReplaySeed(string seed, string approach)
    {
        var g = Fresh();
        var replay = Fresh();
        var r = RngV1.Create(seed,"g1","match");
        var second = RngV1.Create(seed,"g1","match");
        int seq = 0, half = 0, outs = 0, balls = 0, strikes = 0;
        int[] scores = {0,0}, batters = {0,0};
        for (int number=1; ; number++)
        {
            string context = seed + " pitch=" + number + " before=" + r.State + "/" + r.Position;
            try
            {
                int team = half%2;
                Assert(number <= 2000 && half <= 17 && g.Half == (team == 0 ? "top" : "bottom") &&
                    g.Inning == half/2+1 && g.Outs == outs, "start of pitch");
                var input = Input(g,approach);
                var expected = r;
                for (int j=0; j<5; j++)
                {
                    ulong unused;
                    expected = expected.Next(10000,out unused);
                }
                string reason = PitchResolver.Validate(g,r,input);
                Assert(reason == "ok",reason);
                var step = PitchResolver.Step(g,r,input);
                var copy = PitchResolver.Step(replay,second,Input(replay,approach));
                Assert(step.State != g && step.Match != r && Same(expected,step.Match) &&
                    Same(step.Match,copy.Match),"cursor");
                Assert(step.Events.Count > 0 && step.Events.Count == copy.Events.Count,"event count");
                for (int j=0; j<step.Events.Count; j++)
                {
                    var e = step.Events[j];
                    Assert(e.GameId == "g1" && e.Seq == ++seq && Same(e,copy.Events[j]),"event " + seq + " " + e.Type);
                }
                var n = step.State;
                Assert(Same(n,copy.State) && n.PitchNo == number && n.LastSeq == seq,"state");
                var pitch = (PitchEvent)step.Events[0];
                Assert(pitch.PitchNo == number && pitch.PitcherId == (team == 0 ? "BP" : "AP") &&
                    pitch.BatterId == (team == 0 ? "A" : "B") + (batters[team]%9+1),"battery");
                switch (pitch.Result)
                {
                    case "ball": balls++; break;
                    case "foul": if (strikes < 2) strikes++; break;
                    case "miss": case "calledStrike": strikes++; break;
                    case "hbp": case "inPlay": break;
                    default: throw new Exception("pitch result");
                }
                int index = 1;
                if (balls == 4 || strikes == 3 || pitch.Result == "hbp" || pitch.Result == "inPlay")
                {
                    var play = (PlayEvent)step.Events[index++];
                    int runs = play.Moves.Count(m => m.To == 4 && m.Call == "safe");
                    int retired = play.Moves.Count(m => m.Call == "out");
                    Assert(play.PitchNo == number && play.RunsAdded == runs && play.OutsAdded == retired &&
                        outs+retired <= 3 && (outs+retired != 3 || runs == 0),"move ledger");
                    scores[team] += runs;
                    outs += retired;
                    batters[team]++;
                    balls = strikes = 0;
                }
                Assert(n.AwayRuns == scores[0] && n.HomeRuns == scores[1] && n.Balls == balls && n.Strikes == strikes &&
                    n.AwaySlot == batters[0]%9+1 && n.HomeSlot == batters[1]%9+1,"totals");
                string end = null;
                if (half == 16 && outs == 3 && scores[1] > scores[0]) end = "homeAheadAfterTop";
                if (half == 17 && scores[1] > scores[0]) end = "walkOff";
                else if (half == 17 && outs == 3) end = scores[0] == scores[1] ? "draw" : "regulation";
                Assert(n.EndReason == end,"end condition");
                if (end != null)
                {
                    var final = (GameEndedEvent)step.Events[index++];
                    Assert(index == step.Events.Count && final.EndReason == end && final.AwayRuns == scores[0] &&
                        final.HomeRuns == scores[1] && n.Outs == g.Outs,"final");
                    Denied(n,step.Match,input,"staleSeq");
                    Denied(n,step.Match,Input(n),"gameEnded");
                    return n;
                }
                if (outs == 3)
                {
                    var change = (HalfEndedEvent)step.Events[index++];
                    Assert(change.Half == g.Half && change.Inning == g.Inning && n.Bases.All(x => x == null),"change");
                    half++;
                    outs = 0;
                }
                Assert(index == step.Events.Count && n.Outs == outs,"unexpected event or outs");
                g = n;
                replay = copy.State;
                r = step.Match;
                second = copy.Match;
            }
            catch (Exception ex) { throw new Exception(context + ": " + ex.Message,ex); }
        }
    }
}
