using System;
using Soondot.Baseball.Simulation;
using M = Soondot.Baseball.Simulation.MatchSession;

internal static partial class ProgressTests
{
    static void RejectCommand(MatchState s, Command c, string reason)
    {
        var match = s.Match;
        var seq = s.Game.LastSeq;
        int count = s.AcceptedCommands.Count;
        var step = M.Step(s,c);
        Assert(M.Validate(s,c) == reason && step.Reason == reason && step.State == s && step.Events.Count == 0 &&
            s.Match == match && s.Game.LastSeq == seq && s.AcceptedCommands.Count == count,"command: "+reason);
    }

    static void RejectPitch(MatchState s, PitchRequest q, string reason)
    {
        var match = s.Match;
        var ledger = s.Ledger;
        var step = M.StepPitch(s,q);
        Assert(M.ValidatePitch(s,q) == reason && step.Reason == reason && step.State == s && step.Events.Count == 0 &&
            s.Match == match && s.Ledger == ledger,"pitch: "+reason);
    }

    static void SessionRefusals()
    {
        var s = Begin("p60",new[] {70},new[] {70});
        RejectPitch(s,Request(s),"wrongPhase");
        RejectCommand(s,null,"invalidCommand");
        RejectCommand(s,Choose(s,"careful","BR"),"invalidCommand");
        RejectCommand(s,Choose(s,"keep"),"wrongPhase");
        RejectCommand(s,new Command("x","g1",0,"B","aggressive",null,1),"wrongTeam");
        var d = Decide(s,"careful");
        RejectPitch(d,new PitchRequest("g1",1,2,"BR","A2"),"wrongPhase");
        RejectCommand(d,Choose(d,"careful"),"wrongPhase");
        RejectCommand(d,new Command("x","g1",1,"A","keep",null,1),"wrongTeam");
        RejectCommand(d,new Command("x","g1",1,"B","keep",null,2),"wrongPitch");
        foreach (string id in new[] {"BP","B1","AR","missing"})
            RejectCommand(d,Choose(d,"change",id),"invalidTarget");
        var n = Decide(d,"change","BR");
        foreach (var c in n.AcceptedCommands) RejectCommand(n,c,"duplicateCommand");
        RejectCommand(n,new Command("c0","g2",0,"A","keep",null,1),"wrongGame");
        RejectCommand(n,new Command("c0","g1",0,"B","keep",null,1),"duplicateCommand");
        RejectCommand(n,new Command("x","g1",0,"B","keep",null,1),"staleSeq");
        RejectPitch(n,null,"invalidPitch");
        RejectPitch(n,new PitchRequest("g2",-1,1,"BP","A1"),"invalidPitch");
        RejectPitch(n,new PitchRequest("g2",0,1,"BP","A1"),"wrongGame");
        RejectPitch(n,Request(d),"staleSeq");
        RejectPitch(n,new PitchRequest("g1",3,1,"BP","A1"),"wrongPitch");
        RejectPitch(n,new PitchRequest("g1",3,1,"BR","A2"),"wrongPitch");
        RejectPitch(n,new PitchRequest("g1",3,2,"BR","A1"),"wrongPitch");
        typeof(GameState).GetProperty("LastSeq").SetValue(d.Game,int.MaxValue-1);
        RejectCommand(d,Choose(d,"change","BR"),"overflow");
        Assert(d.Game.PitcherId == "BP" && d.Ledger.Count == 1,"no partial decision");
        const string raw = "61c8864680b583eb";
        var exhausted = Begin("p60",new[] {70},new[] {70},RngV1.Restore(raw,"fffffffffffffffa"));
        var switched = Decide(Decide(exhausted,"careful"),"change","BR");
        RejectPitch(switched,Request(switched),"overflow");
        Assert(switched.Game.PitcherId == "BR" && switched.Ledger.Count == 3,"committed change remains");
        var six = ThrowOne(Begin("p60",new[] {0},new[] {0},RngV1.Restore(raw,"0000000000000000")));
        Assert(six.Match.Position == "0000000000000006","raw rejection");
    }
}
