#if UNITY_EDITOR_OSX
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Soondot.Baseball.Simulation;

// Graphical Editor only. Send actual Game View down/up events, never invoke button handlers.
static class C1Smoke
{
    const string Key = "C1Smoke.Active";
    static readonly string[] Steps = {"open", "selected", "cancel", "again", "saving", "changed", "walk", "reopen", "reject", "retry", "keep", "failure", "lost", "verified"};
    static int step, frame;
    static string folder;
    static EditorWindow view;
    static double deadline;

    public static void Run()
    {
        if (Application.isBatchMode) throw new Exception("Game View required");
        foreach (var file in new[] {"Engine.dll","Storage.dll","libslots.dylib"})
        {
            var plugin = AssetImporter.GetAtPath("Assets/Editor/C1/" + file) as PluginImporter;
            if (!plugin || !plugin.GetCompatibleWithEditor() || plugin.GetCompatibleWithAnyPlatform() ||
                plugin.GetCompatibleWithPlatform(BuildTarget.iOS) || plugin.GetCompatibleWithPlatform(BuildTarget.StandaloneOSX))
                throw new Exception("Not Editor-only: " + file);
        }
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Match.unity");
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Init()
    {
        if (!SessionState.GetBool(Key,false)) return;
        deadline = EditorApplication.timeSinceStartup + 180;
        EditorApplication.update += Tick;
    }

    static void Click(float x, float y)
    {
        Send(view,x,y,EventType.MouseDown);
        Send(view,x,y,EventType.MouseUp);
    }

    internal static void Send(EditorWindow view, float x, float y, EventType kind, int button = 0)
    {
        var ui = C1Panel.Active;
        var area = ui.Area;
        float scale = Mathf.Min(area.width/640,area.height/320);
        var pixel = area.center + new Vector2(x-320,y-160)*scale;
        var rect = (Rect)view.GetType().GetProperty("targetInParent",System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).GetValue(view);
        var pos = rect.position + Vector2.Scale(rect.size,new Vector2(pixel.x/ui.Size.x,pixel.y/ui.Size.y));
        view.SendEvent(new Event {type=kind,mousePosition=pos,button=button,clickCount=1});
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception("Timeout " + step);
            if (!EditorApplication.isPlaying || Time.frameCount < 15 || Time.frameCount < frame) return;
            if (!view)
            {
                view = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
                view.Focus();
                UnityEngine.Object.FindAnyObjectByType<MatchPanel>().TestInset = 1;
                folder = Path.GetFullPath("Library/C1Evidence-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                frame = Time.frameCount+10;
                return;
            }
            var ui = C1Panel.Active;
            var lane = ui.Lane;
            if (step == Steps.Length)
            {
                foreach (var name in Steps) if (!File.Exists(Path.Combine(folder,name+".png"))) return;
                Debug.Log("PASS C1 " + Path.GetFileName(folder));
                End(0);
                return;
            }
            if (frame < 0)
            {
                if (!File.Exists(Path.Combine(folder,Steps[step]+".png"))) return;
                switch (step++)
                {
                    case 0: case 2: case 8: Click(476,220); break;
                    case 1:
                        Click(164,220);
                        UnityEngine.Object.FindAnyObjectByType<MatchPanel>().TestInset = -1;
                        break;
                    case 9: Click(164,220); break;
                    case 3: ui.Hold = true; Click(476,278); Click(476,278); break;
                    case 4: Click(164,220); ui.Hold = false; break;
                    case 5: Click(164,220); Click(164,220); break;
                    case 6: ui.Pause(true); ui.Pause(false); Click(164,220); break;
                    case 7: Probe(ui,null); break;
                    case 10: Probe(ui,"write"); break;
                    case 11: Probe(ui,"response"); break;
                    case 12: ui.Pause(true); ui.Pause(false); break;
                }
                frame = Time.frameCount+12;
                return;
            }
            if (step == 10 && ui.Selection == null && lane.Current.Seq == 13 && lane.Ready)
            {
                Click(164,220);
                frame = Time.frameCount+12;
                return;
            }
            if (step == 10 && ui.Selection == "BP")
            {
                Click(476,278);
                frame = Time.frameCount+12;
                return;
            }
            var r = lane.Current;
            string nameHere = Steps[step];
            string line = $"{nameHere} inputs={ui.Inputs} submits={lane.Submits} request={lane.LastRequest} selected={ui.Selection} notice={lane.Notice} stage={r?.Stage} gen={r?.Generation} seq={r?.Seq} digest={r?.Digest} area={ui.Area}";
            Debug.Log(line);
            if ((step < 2 ? ui.Area.xMin <= 0 : ui.Area.xMax >= ui.Size.x) ||
                r == null || r.Seq != new[] {13,13,13,13,13,15,17,17,13,13,14,13,13,15}[step] ||
                lane.Submits != new[] {0,0,0,0,1,1,2,2,1,1,2,1,1,1}[step] ||
                (step == 11 && (!lane.Blocked || !lane.Notice.Contains("space"))) ||
                (step == 12 && (!lane.Interrupted || lane.Blocked)) ||
                (step == 13 && (!lane.Ready || r.Stage != "open")) ||
                ((step == 1 || step == 3 || step == 9) && ui.Selection != "BR") ||
                (step == 2 && ui.Selection != null) || (step == 4 && !lane.Waiting) ||
                (step == 8 && lane.Notice != "invalidTarget")) throw new Exception(line);
            File.AppendAllText(Path.Combine(folder,"ledger.log"),line+"\n"+Encoding.UTF8.GetString(MatchCheckpoint.Export(r.State))+"\n");
            ScreenCapture.CaptureScreenshot(Path.Combine(folder,nameHere+".png"));
            frame = -1;
        }
        catch (Exception e) { Debug.LogException(e); End(1); }
    }

    static void Probe(C1Panel ui, string fault)
    {
        ui.Lane.Suspend();
        ui.NewFixture();
        if (fault != null)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            var store = typeof(C1Lane).GetField("store",flags).GetValue(ui.Lane);
            Func<string,int> probe = stage => stage == fault ? 28 : 0;
            store.GetType().GetProperty("Probe",flags).SetValue(store,probe);
        }
        ui.Lane.Decide(fault == null ? "BP" : "BR");
    }

    static void End(int code)
    {
        SessionState.EraseBool(Key);
        EditorApplication.update -= Tick;
        EditorApplication.Exit(code);
    }
}
#endif
