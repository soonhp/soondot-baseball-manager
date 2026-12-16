using System;
using System.Linq;
using System.Text;
using Soondot.Baseball.Simulation;
using M = Soondot.Baseball.Simulation.MatchSession;

internal static partial class ProgressTests
{
    static MatchState RoundTrip(MatchState s)
    {
        var bytes = MatchCheckpoint.Export(s);
        var result = MatchCheckpoint.Restore(bytes);
        var n = result.State;
        Assert(result.Reason == "ok" && n != s && n.Game != s.Game && n.Game.Home != s.Game.Home &&
            n.Match != s.Match && n.Ai != s.Ai && n.Ratings[0] != s.Ratings[0] && Same(s,n),"independent restore");
        bytes[0] = 0;
        Assert(MatchCheckpoint.Export(n).SequenceEqual(MatchCheckpoint.Export(s)),"detached bytes");
        return n;
    }

    static void DenyBody(byte[] data, string label, string reason = "corrupt")
    {
        var r = MatchCheckpoint.Restore(data);
        Assert(r.Reason == reason && r.State == null,label+": "+r.Reason);
    }

    static void Mutate(string body, string from, string to, string reason = "corrupt")
    {
        int at = body.IndexOf(from,StringComparison.Ordinal);
        Assert(at >= 0,"missing fixture field "+from);
        DenyBody(Encoding.UTF8.GetBytes(body.Remove(at,from.Length).Insert(at,to)),from,reason);
    }

    static string ExtraKeys(int count)
    {
        return string.Join(",",Enumerable.Range(0,count).Select(i => "\"k"+i+"\":"+i));
    }

    static void CheckWidth(string future)
    {
        foreach (int count in new[] {64,65,4096})
        {
            string nested = "\"extra\":{"+ExtraKeys(count)+"}";
            DenyBody(Encoding.UTF8.GetBytes(future.Insert(1,nested+",")),"future Defense "+count,"unsupported");
            foreach (bool season in new[] {true,false})
            {
                string header = season ? "\"saveVersion\":1" : "\"format\":\"match-test\",\"formatVersion\":2";
                string root = ExtraKeys(count-(season ? 1 : 2));
                foreach (string fields in new[] {root,nested})
                {
                    DenyBody(Encoding.UTF8.GetBytes("{"+header+","+fields+"}"),"version first "+count,"unsupported");
                    DenyBody(Encoding.UTF8.GetBytes("{"+fields+","+header+"}"),"version last "+count,"unsupported");
                }
            }
        }
        const string duplicate = ",\"\\u006b0\":1";
        const string prefix = "{\"saveVersion\":1,";
        DenyBody(Encoding.UTF8.GetBytes(prefix+ExtraKeys(63)+duplicate+"}"),"duplicate root key 65");
        DenyBody(Encoding.UTF8.GetBytes(prefix+"\"extra\":{"+ExtraKeys(64)+duplicate+"}}"),"duplicate nested key 65");
        DenyBody(Encoding.UTF8.GetBytes(prefix+ExtraKeys(65)+",}"),"wide trailing comma");
    }

    static void CheckVersions(string body)
    {
        const string version = "\"formatVersion\":1";
        string future = body.Replace(version,"\"formatVersion\":2");
        var cases = new[] {
            body.Replace("\"engineVersion\":\"1\"","\"engineVersion\":\"1.1\""),
            future.Insert(1,"\"label\":\"시험\","),
            future.Insert(1,"\"newValue\":0.5,"),
            "{\"saveVersion\":1,\"name\":\"시험\"}"
        };
        var results = cases.Select(x => MatchCheckpoint.Restore(Encoding.UTF8.GetBytes(x))).ToArray();
        Assert(results.All(r => r.Reason == "unsupported" && r.State == null),
            "engine, label, decimal, season: "+string.Join(",",results.Select(r => r.Reason+"/null="+(r.State == null))));
        Mutate(body,version,"\"formatVersion\":1.0");
        Mutate(body,"\"outs\":1","\"outs\":1e0");
        Mutate(body,"\"g1\"","\"시험\"");
        Mutate(body,"\"rulesVersion\":\"1\"","\"rulesVersion\":\"1.2\"","unsupported");
        const string prefix = "{\"saveVersion\":1,\"extra\":";
        DenyBody(Encoding.UTF8.GetBytes(prefix+"[\"\\uD83D\\uDE00\\n\",-1.25e+3,2147483648]}"),"extensions","unsupported");
        foreach (string bad in new[] {"01","1.","-","1e+","[1,]","\"\\x\"","\"\\u00zz\"","\"\n\"",
            "{\"a\":0,\"\\u0061\":1}","null,\"saveVersion\":2","null}{}"})
            DenyBody(Encoding.UTF8.GetBytes(prefix+bad+"}"),bad);
        DenyBody(Encoding.UTF8.GetBytes(prefix+new string('[',64)+new string(']',64)+"}"),"future depth","tooLarge");
        var invalid = Encoding.UTF8.GetBytes(prefix+"\"x\"}");
        invalid[invalid.Length-3] = 0xff;
        DenyBody(invalid,"future utf8");
        DenyBody(Encoding.UTF8.GetBytes(body.Insert(1,ExtraKeys(65)+",")),"wide v1");
        CheckWidth(future);
    }

    static void CheckCorruption(MatchState change, MatchState walk)
    {
        string b = Body(change), w = Body(walk);
        DenyBody(null,"null");
        DenyBody(new byte[] {0xff},"utf8");
        DenyBody(new byte[16*1024*1024+1],"size","tooLarge");
        Assert(MatchCheckpoint.Restore(Encoding.UTF8.GetBytes(b.PadRight(16*1024*1024))).Reason == "ok","inclusive size");
        DenyBody(Encoding.UTF8.GetBytes("{\"x\":"+new string('[',63)+new string(']',63)+"}"),"depth 64");
        var game = b.Substring(b.IndexOf("[{",StringComparison.Ordinal)+1);
        game = game.Substring(0,game.Length-2);
        Mutate(b,game,game+","+game);
        Mutate(b,game,"");
        DenyBody(Encoding.UTF8.GetBytes("{\"x\":"+new string('[',64)+new string(']',64)+"}"),"depth","tooLarge");
        DenyBody(Encoding.UTF8.GetBytes("{\"saveVersion\":1}"),"season","unsupported");
        DenyBody(Encoding.UTF8.GetBytes("\ufeff"+b),"bom");
        DenyBody(Encoding.UTF8.GetBytes(b+"{}"),"suffix");
        DenyBody(Encoding.UTF8.GetBytes(b.Substring(0,b.Length-1)),"truncated");
        Mutate(b,"\"formatVersion\":1","\"formatVersion\":2","unsupported");
        Mutate(b,"\"engineVersion\":\"1\"","\"engineVersion\":\"2\"","unsupported");
        Mutate(b,"\"rulesVersion\":\"1\"","\"rulesVersion\":\"2\"","unsupported");
        Mutate(b,"\"outs\":1","\"outs\":1,\"outs\":1");
        Mutate(b,"\"outs\":1","\"outs\":0");
        Mutate(b,"\"awayRuns\":0","\"awayRuns\":1");
        Mutate(b,"\"contact\":50","\"contact\":101");
        Mutate(b,"\"lastSeq\":15","\"lastSeq\":2147483648");
        Mutate(b,"\"lastSeq\":15","\"lastSeq\":\"15\"");
        Mutate(b,"\"seq\":5","\"seq\":6");
        Mutate(b,"\"pitchNo\":4","\"pitchNo\":3");
        Mutate(b,"\"scopeId\":\"g1\"","\"scopeId\":\"g2\"");
        Mutate(b,"\"ai\"","\"visual\"");
        Mutate(b,"a6800ba8551e8126","A6800ba8551e8126");
        Mutate(b,"0000000000000032","0000000000000031");
        Mutate(b,"\"Removed\"","\"Bench\"");
        Mutate(b,"\"Pitch\"","\"Defense\"");
        Mutate(b,"\"aggressive\"","\"careful\"");
        Mutate(b,"[\"BP\",\"BR\"]","[\"BP\"]");
        Mutate(b,"[\"c12\",\"c13\"]","[\"c13\",\"c12\"]");
        Mutate(b,"\"commandId\":\"c13\"","\"commandId\":\"c12\"");
        Mutate(b,"\"targetId\":\"BR\"","\"targetId\":\"BP\"");
        Mutate(b,"\"effectivePitchNo\":11","\"effectivePitchNo\":12");
        Mutate(b,"\"expectedLastSeq\":13","\"expectedLastSeq\":14");
        Mutate(w,"\"responsiblePitcherId\":\"BP\"","\"responsiblePitcherId\":\"BR\"");
        Mutate(w,"\"runsAdded\":0","\"runsAdded\":1");
        Mutate(w,"\"thirdOutKind\":null","\"thirdOutKind\":\"force\"");
        foreach (var text in new[] {b,w})
            DenyBody(Encoding.UTF8.GetBytes(text.Substring(0,text.LastIndexOf(",{\"seq\":",StringComparison.Ordinal))+"]}]}"),"split bundle");
        Mutate(b,"\"fieldTo\":\"SS\"","\"fieldTo\":\"RF\"");
        Assert(Body(change) == b && Body(walk) == w,"originals unchanged");
    }

    public static void CheckpointProcess(string[] args)
    {
        if (args.Single() == "segment") { Segment(); return; }
        Assert(args.Single() == "checkpoint","mode");
        for (int trial=0; trial<3; trial++) ProcessReplay();
        Console.WriteLine("PASS synthetic p2023 C1/C2 x3: 255 pitches, 378 events, 4-5, differences=0");
        var s = RoundTrip(StopAt("p2023",10));
        var d = RoundTrip(Decide(s,"aggressive"));
        CheckVersions(Body(d));
        var change = RoundTrip(Decide(d,"change","BR"));
        var walk = RoundTrip(ThrowOne(change));
        CheckCorruption(change,walk);
        var fresh = RoundTrip(Begin("p60",new[] {70},new[] {70,69,70}));
        var saved = RoundTrip(Decide(Decide(fresh,"careful"),"change","BR"));
        var cool = RoundTrip(ThrowOne(saved));
        Assert(!cool.FatigueAcknowledged.Contains("BR") &&
            M.Warnings(RoundTrip(ThrowOne(cool)),null) == MatchWarning.Fatigue,"rearmed");
        var combined = RoundTrip(Decide(StopAt("p125",6),"aggressive"));
        Assert(M.Warnings(combined,"BR") == (MatchWarning.ScoringPosition|MatchWarning.Fatigue|MatchWarning.Candidate) &&
            RoundTrip(Decide(combined,"keep")).ScoringAcknowledged,"combined warnings");
        var raw = RngV1.Restore("61c8864680b583eb","0000000000000000");
        Assert(RoundTrip(ThrowOne(Begin("p60",new[] {0},new[] {0},raw))).Match.Position == "0000000000000006","raw rejection");
        Console.WriteLine("PASS checkpoint boundaries");
    }
}
