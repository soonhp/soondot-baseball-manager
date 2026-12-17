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
        script = Exercise().GetEnumerator();
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("C2 timeout");
            if (!EditorApplication.isPlaying || Time.frameCount < Math.Max(15,next)) return;
            if (script.MoveNext()) { next = Time.frameCount + script.Current; return; }
            Debug.Log("PASS C2 " + Path.GetFileName(folder));
            End(0);
        }
        catch (Exception e) { Debug.LogException(e); End(1); }
    }

    static void End(int code)
    {
        SessionState.EraseBool(Key);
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
            File.AppendAllText(Path.Combine(folder,"ledger.log"),line+"\n");
            File.WriteAllBytes(path+".s1",MatchCheckpoint.Export(r.State));
            foreach (string slot in new[] {"A","B"}) File.Copy(Path.Combine(Lane.DirectoryPath,slot),path+"."+slot);
            ScreenCapture.CaptureScreenshot(path+".png");
            while (!File.Exists(path+".png")) yield return 1;
        }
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
