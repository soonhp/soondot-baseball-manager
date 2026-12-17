#if UNITY_EDITOR_OSX
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Soondot.Baseball.Simulation;

static class C2Smoke
{
    internal const string Key = "C2Smoke.Active";
    static EditorWindow view;
    static string folder;
    static IEnumerator<int> script;
    static int next;
    static double deadline;
    static C1Panel UI => C1Panel.Active;
    static C1Lane Lane => UI.Lane;

    const string RestartKey = "Restart.Case";
    static string Case => SessionState.GetString(RestartKey,"");
    internal static bool Restarting => Case != "";
    static bool Half => Case[1] == '2';
    static char Phase => Case[2];
    static int Boundary => Half ? 39 : 15;
    static int Final => Half ? 40 : 17;
    static string Root => SessionState.GetString("Restart.Root","");

    public static void Restart()
    {
        string test = Environment.GetEnvironmentVariable("RESTART_CASE");
        string id = Environment.GetEnvironmentVariable("RESTART_ID");
        if (!System.Text.RegularExpressions.Regex.IsMatch(test,@"\AC[12][ABC]\z") ||
            !System.Text.RegularExpressions.Regex.IsMatch(id,@"\ARestart-[a-zA-Z0-9]{8}\z"))
            throw new ArgumentException("Invalid test");
        SessionState.SetString(RestartKey,test);
        SessionState.SetString("Restart.Root",Path.GetFullPath("Library/"+id));
        Run();
    }

    internal static void Attach(C1Lane lane)
    {
        var path = Path.Combine(Root,"slots");
        if (Phase == 'A' && !Directory.Exists(path)) lane.Start(path,Half);
        else if (Phase == 'B' || Phase == 'C') lane.Restart(path,Phase == 'B' ? Boundary : Final);
        else throw new InvalidOperationException("Not fresh");
    }

    public static void Run()
    {
        if (Application.isBatchMode) throw new Exception("Game View required");
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Match.unity");
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Init()
    {
        if (!SessionState.GetBool(Key,false)) return;
        deadline = EditorApplication.timeSinceStartup + 180;
        script = (Restarting ? AcrossProcesses() : Exercise()).GetEnumerator();
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("C2 timeout");
            if (!EditorApplication.isPlaying || Time.frameCount < Math.Max(15,next)) return;
            if (script.MoveNext()) { next = Time.frameCount + script.Current; return; }
            if (Restarting) Debug.Log($"PASS restart {Case} pid={System.Diagnostics.Process.GetCurrentProcess().Id}");
            else Debug.Log("PASS C2 " + Path.GetFileName(folder));
            End(0);
        }
        catch (Exception e) { Debug.LogException(e); End(1); }
    }

    static void End(int code)
    {
        SessionState.EraseBool(Key);
        SessionState.EraseString(RestartKey);
        EditorApplication.update -= Tick;
        EditorApplication.Exit(code);
    }

    static void Down(int x=164, int button=0) => C1Smoke.Send(view,x,216,EventType.MouseDown,button);
    static void Up(int x=164, int button=0) => C1Smoke.Send(view,x,216,EventType.MouseUp,button);
    static void Click(int x=164) { Down(x); Up(x); }
    static void Cycle() { UI.Pause(true); UI.Pause(false); }

    static IEnumerable<int> Capture(string name, int seq, int inputs, int submits, int acks, bool waiting=false)
    {
        foreach (int inset in new[] {1,-1})
        {
            UnityEngine.Object.FindAnyObjectByType<MatchPanel>().TestInset = inset;
            yield return 10;
            var r = Lane.Current;
            var key = name + (inset == 1 ? "-left" : "-right");
            var path = Path.Combine(folder,key);
            string line = $"{key} inputs={UI.Inputs} submits={Lane.Submits} ack={Lane.Acks} waiting={Lane.Waiting} request={Lane.LastRequest} notice={Lane.Notice} stage={r.Stage} gen={r.Generation} seq={r.Seq} digest={r.Digest} area={UI.Area}";
            if (r.Seq != seq || inputs != UI.Inputs || submits != Lane.Submits || acks != Lane.Acks ||
                Lane.Waiting != waiting || (inset == 1 ? UI.Area.xMin <= 0 : UI.Area.xMax >= UI.Size.x))
                throw new Exception(line);
            File.AppendAllText(Path.Combine(folder,"ledger.log"),line+$" match={r.State.Match.Position} ai={r.State.Ai.Position}\n");
            File.WriteAllBytes(path+".s1",MatchCheckpoint.Export(r.State));
            foreach (string slot in new[] {"A","B"}) File.Copy(Path.Combine(Lane.DirectoryPath,slot),path+"."+slot);
            ScreenCapture.CaptureScreenshot(path+".png");
            while (!File.Exists(path+".png")) yield return 1;
        }
    }

    static IEnumerable<int> AcrossProcesses()
    {
        view = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
        view.Focus();
        folder = Root;
        int start = Phase == 'A' ? (Half ? 36 : 13) : Phase == 'B' ? Boundary : Final;
        foreach (var n in Capture(Phase+"-open",start,0,0,0)) yield return n;
        if (!Lane.Ready || Lane.Current.Stage != "open" || Lane.LastRequest != null) throw new Exception("not idle");
        if (Phase != 'C')
        {
            bool change = Phase == 'A' && !Half;
            if (change) { Click(476); yield return 8; }
            int x = change ? 476 : 164, y = change ? 278 : 216;
            UI.Hold = true;
            C1Smoke.Send(view,x,y,EventType.MouseDown);
            yield return 8;
            if (Lane.Busy || Lane.Submits != 0) throw new Exception("held press");
            C1Smoke.Send(view,x,y,EventType.MouseUp);
            C1Smoke.Send(view,x,y,EventType.MouseDown);
            C1Smoke.Send(view,x,y,EventType.MouseUp);
            yield return 8;
            if (!Lane.Waiting || Lane.Current.Seq != start) throw new Exception("delivery");
            Click(); UI.Hold = false;
            foreach (var n in Capture(Phase+"-ack",Phase == 'A' ? Boundary : Final,change ? 2 : 1,1,1)) yield return n;
            if (!Lane.Ready || Lane.Current.Stage != "ack") throw new Exception("no ack");
        }
        else
        {
            Click(); Click(); yield return 8;
            if (UI.Inputs != 0 || Lane.Submits != 0 || Lane.Busy) throw new Exception("extra pitch");
        }
        Lane.Suspend();
        if (Lane.Blocked || Lane.FirstFailure != null || Lane.Busy) throw new Exception("unclean close");
    }

    static IEnumerable<int> Exercise()
    {
        view = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
        view.Focus();
        folder = Path.GetFullPath("Library/C2Evidence-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach (var n in Capture("before",36,0,0,0)) yield return n;
        for (int i=0; i<2; i++)
        {
            int seq = i == 0 ? 36 : 39;
            int inputs = i*2;
            Down(); Up(600); Up(); Down(164,1); Up(164,1);
            Down(); yield return 6;
            Cycle(); Up(); Click(); yield return 6;
            if (UI.Inputs != inputs || Lane.Busy) throw new Exception("stray press");
            UI.Hold = true;
            Down(); Down(164,1); Up(164,1); yield return 6;
            if (Lane.Busy || Lane.Submits != i) throw new Exception("hold");
            Up(); Click(); Click(476);
            foreach (var n in Capture("waiting"+i,seq,inputs+1,i+1,i+1,true)) yield return n;
            Click(); UI.Hold = false;
            foreach (var n in Capture(i == 0 ? "half" : "first",i == 0 ? 39 : 40,inputs+1,i+1,i+1)) yield return n;
            if (Lane.Current.Stage != "ack") throw new Exception("missing ack");
            Click(476); Click(476); Click();
            foreach (var n in Capture(i == 0 ? "resume" : "reopen",i == 0 ? 39 : 40,inputs+2,i+1,i+1)) yield return n;
            if (Lane.Current.Stage != "open") throw new Exception("missing reopen");
        }
        Click(); yield return 6;
        if (Lane.Submits != 2 || UI.Inputs != 4) throw new Exception("repeated pitch");
        Lane.Suspend();
        UI.NewFixture();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var store = typeof(C1Lane).GetField("store",flags).GetValue(Lane);
        Func<string,int> fault = stage => stage == "write" ? 5 : 0;
        store.GetType().GetProperty("Probe",flags).SetValue(store,fault);
        yield return 8;
        Click(); yield return 10;
        Cycle(); Click();
        foreach (var n in Capture("failure",36,5,1,0)) yield return n;
        if (!Lane.Blocked || Lane.FirstFailure.Reason != "media") throw new Exception("media unlocked");
    }
}
#endif
