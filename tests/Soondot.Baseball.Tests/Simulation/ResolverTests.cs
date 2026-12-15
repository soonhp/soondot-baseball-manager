using System;
using System.Linq;
using Soondot.Baseball.Simulation;

internal static partial class ProgressTests
{
    static GameState Fresh() => GameProgress.Start("g1", Side("A"), Side("B")).State;
    static PitchInput Input(GameState g, string approach = "careful") =>
        new PitchInput(g.GameId,g.LastSeq,g.PitchNo+1,g.PitcherId,g.BatterId,
            50,50,50,50,50,50,50,50,0,approach);

    static void Denied(GameState g, RngV1 r, PitchInput p, string expected = "invalidPitch")
    {
        var before = g == null ? null : typeof(GameState).GetProperties().Select(x => x.GetValue(g)).ToArray();
        var cursor = r?.State + r?.Position;
        Assert(PitchResolver.Validate(g,r,p) == expected, expected);
        var step = PitchResolver.Step(g,r,p);
        Assert(step.State == g && step.Match == r && step.Events.Count == 0, "atomic " + expected);
        Assert(cursor == r?.State + r?.Position && (g == null ||
            before.SequenceEqual(typeof(GameState).GetProperties().Select(x => x.GetValue(g)))), "unchanged");
    }

    static void ResolverTests()
    {
        int baseline = checks;
        var g = Fresh();
        var r = RngV1.Create("b2_000","g1","match");
        var p = Input(g);
        Denied(null,r,p);
        Denied(g,null,p);
        Denied(g,r,null);
        Denied(g,r,Input(g,null));
        Denied(g,r,Input(g,"Careful"));
        var exhausted = RngV1.Restore(r.State,"ffffffffffffffff");
        Denied(g,exhausted,Sample(game:"x",seq:1,number:0));
        Denied(g,exhausted,Sample(game:"x",seq:1),"wrongGame");
        Denied(g,exhausted,Sample(seq:1,number:2),"staleSeq");
        Denied(g,exhausted,Sample(number:2),"wrongPitch");
        Denied(g,exhausted,Sample(pitcher:"AP"),"wrongPitch");
        Denied(g,exhausted,Sample(batter:"A2"),"wrongPitch");
        Denied(g,r,Sample(game:"g1\n"));
        Denied(g,r,Sample(pitcher:null));
        Denied(g,r,Sample(batter:""));
        Denied(g,r,Sample(seq:-1));
        Denied(g,r,Sample(seq:2147483648L));
        Denied(g,r,Sample(number:2147483648L));
        for (int i=0; i<9; i++)
        {
            Denied(g,r,Sample(i,i == 8 ? -1 : 0));
            Denied(g,r,Sample(i,101));
            Assert(PitchResolver.Validate(g,r,Sample(i,i == 8 ? 0 : 1)) == "ok" &&
                PitchResolver.Validate(g,r,Sample(i,100)) == "ok", "rating limits");
        }
        Denied(g,r,Sample(0,int.MinValue));
        Denied(g,exhausted,p,"overflow");
        Denied(g,RngV1.Restore(r.State,"fffffffffffffffb"),p,"overflow");
        // 3982 4256 2299 4130 5091: zone, swing, contact, double.
        var last = RngV1.Restore(r.State,"fffffffffffffffa");
        var step = PitchResolver.Step(g,last,p);
        Assert(step.Match.State == "32d5fdb8cb50c650" && step.Match.Position == "ffffffffffffffff" &&
            ((PlayEvent)step.Events[1]).Kind == "double" && step.State.Bases[1].PlayerId == "A1", "last cursor");
        // First raw is zero and rejected. Then 7535 5700 5679 2444 4747.
        const string reject = "61c8864680b583eb";
        Denied(g,RngV1.Restore(reject,last.Position),p,"overflow");
        var six = PitchResolver.Step(g,RngV1.Restore(reject,"0000000000000000"),p);
        Assert(six.Match.State == "1715609f7c746c69" && six.Match.Position == "0000000000000006" &&
            six.Events.Count == 1 && six.State.Balls == 1, "rejected raw");
        typeof(GameState).GetProperty("LastSeq").SetValue(g,int.MaxValue-1);
        Denied(g,r,Input(g),"overflow");
        CutVectors();
        ResolverGames();
        Console.WriteLine("PASS {0} resolver checks",checks-baseline);
    }

    static PitchInput Sample(int index = 0, int value = 50, string game = "g1", long seq = 0,
        long number = 1, string pitcher = "BP", string batter = "A1")
    {
        int[] a = {50,50,50,50,50,50,50,50,0};
        a[index] = value;
        return new PitchInput(game,seq,number,pitcher,batter,a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],a[8]);
    }
}
