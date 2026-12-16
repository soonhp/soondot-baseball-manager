using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Soondot.Baseball.Simulation;
using M = Soondot.Baseball.Simulation.MatchSession;

internal static partial class ProgressTests
{
    static string Body(MatchState s) => Encoding.UTF8.GetString(MatchCheckpoint.Export(s));

    static MatchState AdvanceFixture(MatchState s)
    {
        Assert(s.Game.PitchNo < 256 && !s.Game.Ended,"fixture bounds");
        if (s.Phase == MatchPhase.Offense) return Decide(s,s.Game.PitchNo == 10 ? "aggressive" : "careful");
        if (s.Phase == MatchPhase.Defense)
        {
            if (s.Game.PitchNo == 10) return Decide(s,"change","BR");
            if (s.Game.Half == "top") RejectCommand(s,Choose(s,"change","BP"),"reentryDenied");
            return Decide(s,"keep");
        }
        return ThrowOne(s);
    }

    static MatchState Opening() => Begin("p2023",Enumerable.Repeat(69,10).Concat(new[] {70}).ToArray(),new[] {70});

    static void CheckBoundary(MatchState s)
    {
        var g = s.Game;
        Assert(g.GameId == "g1" && s.Ai.State == "0af8784edfa514b6" && s.Ai.Position == "0000000000000000","ai");
        if (g.LastSeq == 13 || g.LastSeq == 15)
        {
            Assert(g.PitchNo == 10 && g.Balls == 3 && g.Strikes == 1 && s.Approach == "aggressive" &&
                g.Bases[0].PlayerId == "A2" && g.Bases[0].ResponsiblePitcherId == "BP" && g.BatterId == "A3" &&
                s.Match.State == "a6800ba8551e8126" && s.Match.Position == "0000000000000032","before walk");
            if (g.LastSeq == 13)
            {
                Assert(s.Phase == MatchPhase.Defense && g.PitcherId == "BP" &&
                    M.Warnings(s,"BR").HasFlag(MatchWarning.Candidate),"waiting for defense");
                RejectPitch(s,Request(s),"wrongPhase");
            }
            else
            {
                Assert(s.Phase == MatchPhase.Pitch && g.PitcherId == "BR" && s.Ledger[13].Type == "decision" &&
                    s.Ledger[14].Type == "pitcherChanged" && g.Players.Single(p => p.PlayerId == "BP").Status == Participation.Removed &&
                    s.FatigueAcknowledged.SequenceEqual(new[] {"BP","BR"}),"accepted once");
                RejectCommand(s,new Command("c13","g1",13,"B","change","BR",11),"duplicateCommand");
            }
        }
        else if (g.LastSeq == 17)
        {
            var pitch = (PitchEvent)s.Ledger[15].Payload;
            Assert(pitch.PitchNo == 11 && pitch.PitcherId == "BR" && pitch.BatterId == "A3" &&
                ((PlayEvent)s.Ledger[16].Payload).Kind == "walk" && s.Approach == "careful" &&
                g.Bases[1].PlayerId == "A2" && g.Bases[1].ResponsiblePitcherId == "BP" &&
                g.Bases[0].PlayerId == "A3" && g.Bases[0].ResponsiblePitcherId == "BR" &&
                s.Match.State == "bd956c47d192ed8f" && s.Match.Position == "0000000000000037","walk");
            RejectPitch(s,new PitchRequest("g1",15,11,"BR","A3"),"staleSeq");
        }
        else if (!g.Ended)
        {
            Assert(s.Ledger.Last().Type == "halfEnded" && g.Inning == 1 && g.Half == "bottom" &&
                g.Outs == 0 && g.Balls == 0 && g.Strikes == 0 && g.Bases.All(r => r == null) &&
                g.HomeSlot == 1 && g.AwaySlot == s.Ledger.Count(e => e.Type == "play")%9+1,"continued half");
        }
        else
        {
            Assert(s.Phase == MatchPhase.Ended && s.Ledger.Last().Type == "gameEnded" && g.PitchNo == 255 &&
                g.LastSeq == 378 && g.AwayRuns == 4 && g.HomeRuns == 5 &&
                s.Match.State == "bdf5844a708a41a3" && s.Match.Position == "00000000000004fb" &&
                s.Ledger.Select(e => e.Payload).OfType<PitchEvent>().Count(p => p.PitchNo == 11) == 1,"final");
            RejectPitch(s,Request(s),"gameEnded");
            RejectCommand(s,Choose(s,"keep"),"gameEnded");
        }
    }

    // Only the final line of the previous, exited process enters this process.
    // Empty stdin starts the writer; readers never create an opening state.
    static void Segment()
    {
        string input = Console.In.ReadToEnd();
        var s = input.Length == 0 ? Opening() : MatchCheckpoint.Restore(Encoding.UTF8.GetBytes(input)).State;
        if (input.Length != 0) CheckBoundary(s);
        Console.WriteLine(Body(s));
        if (s.Game.Ended) return;
        bool stopAtHalf = s.Game.LastSeq == 17;
        do
        {
            s = AdvanceFixture(s);
            if (s.Game.LastSeq == 13)
            {
                var q = new MemoryQueue { Published = s };
                q.Save(M.Step(s,Choose(s,"change","BR")),false);
                q.Advance();
                Assert(q.Published == s && q.Requests == 0,"failed publication");
                s = q.Published;
            }
            Console.WriteLine(Body(s));
        } while (!s.Game.Ended && s.Game.LastSeq != 13 && s.Game.LastSeq != 15 && s.Game.LastSeq != 17 &&
            !(stopAtHalf && s.Ledger.Last().Type == "halfEnded"));
    }

    static void ProcessReplay()
    {
        var control = Opening();
        string checkpoint = "";
        var start = new ProcessStartInfo("mono","\""+typeof(ProgressTests).Assembly.Location+"\" segment") {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        for (int i=0; i<6; i++)
        {
            using (var child = Process.Start(start))
            {
                child.StandardInput.Write(checkpoint);
                child.StandardInput.Close();
                string line;
                int count = 0;
                while ((line = child.StandardOutput.ReadLine()) != null)
                {
                    var before = control;
                    if (count++ != 0) control = AdvanceFixture(control);
                    string expected = Body(control);
                    if (line != expected) throw new Exception(string.Format(
                        "seq={0} previous={1}/{2} input={3} pitch={4} expected={5} actual={6}",
                        control.Game.LastSeq,before.Match.State,before.Match.Position,before.Phase,before.Game.PitchNo+1,expected,line));
                    checkpoint = line;
                }
                child.WaitForExit();
                Assert(child.ExitCode == 0 && (i == 5 ? count == 1 : count > 1),"segment completed");
                if (i < 3) Assert(control.Game.LastSeq == new[] {13,15,17}[i],"C1 cut");
                else Assert(control.Game.Ended == (i >= 4),"C2 cut");
                CheckBoundary(control);
                if (i == 3) Mutate(checkpoint,"\"halfEnded\"","\"gameEnded\"");
                if (i == 4) Mutate(checkpoint,"\"gameEnded\"","\"halfEnded\"");
            }
        }
    }
}
