using System.Linq;
using Soondot.Baseball.Simulation;

internal static partial class ProgressTests
{
    // Decimal initial states pin real streams, not injectable rolls. Check the
    // targeted draw and the complete cursor even when the pitch ends early.
    static PitchStep Vector(GameState g, int state, int index, int expected, string outcome, PitchInput input = null)
    {
        var r = RngV1.Restore(state.ToString("x16"),"0000000000000000");
        var end = r;
        for (int i=0; i<5; i++)
        {
            ulong value;
            end = end.Next(10000,out value);
            if (i == index) Assert((int)value == expected,"fixture " + state);
        }
        var p = input ?? Input(g);
        Assert(PitchResolver.Validate(g,r,p) == "ok", "legal " + state);
        var step = PitchResolver.Step(g,r,p);
        var pitch = (PitchEvent)step.Events[0];
        string actual = pitch.Result == "inPlay" ? ((PlayEvent)step.Events[1]).Kind : pitch.Result;
        Assert(actual == outcome && pitch.Swing == (outcome != "hbp" && outcome != "ball" && outcome != "calledStrike") &&
            Same(end,step.Match), "vector " + state + ": " + actual + " vs " + outcome);
        return step;
    }

    static void CutVectors()
    {
        var g = Fresh();
        var aggressive = Input(g,"aggressive");
        var tired = Sample(8,100);
        var skilled = Sample(0,100);
        Vector(g,21838,0,79,"hbp");
        Vector(g,1709,0,80,"out");
        Vector(g,15995,0,4579,"calledStrike",tired);
        Vector(g,38560,0,4580,"calledStrike");
        Vector(g,38560,0,4580,"ball",tired);
        Vector(g,28885,0,5579,"calledStrike");
        Vector(g,28885,0,5579,"ball",tired);
        Vector(g,6018,0,5580,"ball");
        Vector(g,6018,0,5580,"calledStrike",Sample(6,51));
        Vector(g,6018,0,5580,"calledStrike",Sample(7,51));
        Vector(g,6299,1,2499,"single");
        Vector(g,6299,1,2499,"ball",Sample(2,51));
        Vector(g,8492,1,2500,"ball");
        Vector(g,8492,1,2500,"foul",aggressive);
        Vector(g,8047,1,3699,"single",aggressive);
        Vector(g,67180,1,3700,"ball",aggressive);
        Vector(g,8845,1,6499,"single");
        Vector(g,8306,1,6500,"calledStrike");
        Vector(g,8306,1,6500,"out",aggressive);
        Vector(g,13046,1,7699,"calledStrike");
        Vector(g,13046,1,7699,"single",aggressive);
        Vector(g,9018,1,7700,"calledStrike",aggressive);
        Vector(g,14880,2,7499,"foul");
        Vector(g,14880,2,7499,"miss",Sample(5,51));
        Vector(g,62230,2,7500,"miss");
        Vector(g,62230,2,7500,"out",skilled);
        Vector(g,32690,2,7999,"miss");
        Vector(g,32690,2,7999,"single",skilled);
        Vector(g,37736,2,8000,"miss",skilled);
        Vector(g,19664,3,3800,"homeRun",Sample(1,51));
        Vector(g,9969,3,3850,"triple",Sample(3,51));
        Vector(g,23283,3,5600,"single",Sample(4,49));
        for (int mask=0; mask<8; mask++)
        for (int outs=0; outs<3; outs++) Matrix(mask,outs);
    }

    static void Matrix(int mask, int outs)
    {
        var g = Fresh();
        for (int i=0; i<outs; i++) g = Retire(g);
        for (int i=3; i>=1; i--)
            if ((mask & (1 << (i-1))) != 0)
                g = Send(g,"inPlay",Play("error",null,Safe(g,0,i))).State;
        bool tag = (mask & 4) != 0 && outs < 2;
        string fly = tag ? "sacFly" : "out";
        Vector(g,36894,3,3499,"foul");
        Vector(g,51591,3,3500,"homeRun");
        Vector(g,40903,3,3799,"homeRun");
        Vector(g,19664,3,3800,"triple");
        Vector(g,27877,3,3849,"triple");
        Vector(g,9969,3,3850,"double");
        Vector(g,13889,3,4299,"double");
        Vector(g,76308,3,4300,"single");
        Vector(g,81083,3,5599,"single");
        Vector(g,23283,3,5600,"error");
        Vector(g,44943,3,5749,"error");
        Vector(g,38161,3,5750,fly);
        Vector(g,103563,3,6999,fly);
        Vector(g,276345,3,7000,"out");
        var score = (PlayEvent)Vector(g,490901,4,4999,"single").Events[1];
        var hold = (PlayEvent)Vector(g,242308,4,5000,"single").Events[1];
        Assert(score.Moves.Select(m => m.From).SequenceEqual(score.Moves.Select(m => m.From).OrderByDescending(x => x)),"lead first");
        Assert((score.ThrowTo == 4) == ((mask & 2) != 0) && hold.ThrowTo == null &&
            score.RunsAdded-hold.RunsAdded == ((mask & 2) != 0 ? 1 : 0),"throw home");
        var caught = (PlayEvent)Vector(g,409517,4,4999,fly).Events[1];
        Assert(caught.ThirdOutKind == (outs == 2 ? "beforeFirst" : null) && (!tag ||
            (caught.ThrowTo == 4 && caught.Moves[0].Call == "out" && caught.Moves[1].Call == "safe" &&
             caught.Moves[1].To == 4 && caught.RunsAdded == 1)),"catch then tag");
        Vector(g,150430,4,5000,"out");
    }
}
