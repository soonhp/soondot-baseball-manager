#if UNITY_EDITOR_OSX
using System;
using System.IO;
using System.Linq;
using Soondot.Baseball.Simulation;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
sealed class C1Panel
{
    public static C1Panel Active { get; private set; }
    public C1Lane Lane { get; private set; }
    public string Selection { get; private set; }
    public int Inputs { get; private set; }
    internal bool Hold;
    bool paused, failed, reopen;
    int unlock;
    string armed;
    GUIStyle label;
    static readonly Color Mint = new Color32(92,239,191,255);
    static readonly Color Slate = new Color32(30,53,75,255);
    static readonly Color Ink = new Color32(10,24,39,255);
    static readonly Color Amber = new Color32(255,201,104,255);

    static C1Panel()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Active?.Pause(true);
                Active = null;
            }
            if (state != PlayModeStateChange.EnteredPlayMode || SessionState.GetBool("MatchSmoke.Active",false)) return;
            var panel = UnityEngine.Object.FindAnyObjectByType<MatchPanel>();
            if (!panel) return;
            Active = new C1Panel();
            var session = Active;
            panel.DrawSession = () => session.Draw(panel.SessionArea);
            panel.Pump = Active.Tick;
            panel.Suspend = Active.Pause;
            if (C2Smoke.Restarting)
            {
                session.Lane = new C1Lane();
                session.Guard(() => C2Smoke.Attach(session.Lane));
            }
            else session.NewFixture();
        };
        EditorApplication.pauseStateChanged += state => Active?.Pause(state == PauseState.Paused);
    }

    [MenuItem("Baseball/Play first half transition")]
    static void PlayHalf()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        SessionState.SetBool("Baseball.NextHalf",true);
        EditorApplication.EnterPlaymode();
    }

    internal void NewFixture()
    {
        Lane = new C1Lane();
        bool half = SessionState.GetBool(C2Smoke.Key,false) || SessionState.GetBool("Baseball.NextHalf",false);
        SessionState.EraseBool("Baseball.NextHalf");
        Guard(() => Lane.Start(Path.GetFullPath("Library/C1/" + Guid.NewGuid().ToString("N")),half));
    }


    void Guard(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            failed = true;
            Lane.Suspend();
            Debug.LogError("C1 stopped: " + e.GetType().Name);
        }
        if (Lane.Blocked)
        {
            // Retain the original incident outside the slot directory, including
            // when the volume could not write a quarantine marker.
            if (Lane.Notice.StartsWith("media",StringComparison.Ordinal))
                SessionState.SetString("C1.Media." + Lane.FixtureId,Lane.Notice);
            Debug.LogWarning("C1 stopped: " + Lane.FixtureId + " / " + Lane.Notice);
        }
    }

    public void Pause(bool value)
    {
        if (paused == value || failed) return;
        paused = value;
        reopen = false;
        Selection = armed = null;
        unlock = Time.frameCount + 2;
        if (paused) Guard(Lane.Suspend);
        else Guard(Lane.Resume);
    }

    void Tick()
    {
        if (reopen) { Pause(true); Pause(false); return; }
        if (paused || failed || !Lane.Busy || Lane.Blocked || Lane.Interrupted) return;
        if (!Lane.Waiting) Guard(Lane.Execute);
        else if (!Hold)
        {
            Guard(Lane.Delivery);
            unlock = Time.frameCount + 2;
        }
    }

    void Row(int y, string text, int size, Color color)
    {
        label.fontSize = size;
        label.normal.textColor = color;
        GUI.Label(new Rect(16,y,608,32),text,label);
    }

    // A release is valid only for the exact action that received the press.
    bool Button(int x, int y, string text)
    {
        var rect = new Rect(x,y,296,50);
        GUI.DrawTexture(rect,Texture2D.whiteTexture,ScaleMode.StretchToFill,false,0,Mint,0,8);
        label.fontSize = 18;
        label.normal.textColor = Ink;
        GUI.Label(rect,text,label);
        var e = Event.current;
        if (Time.frameCount < unlock || e.button != 0 || !rect.Contains(e.mousePosition)) return false;
        if (e.type == EventType.MouseDown && armed == null) { armed = text; e.Use(); }
        if (e.type != EventType.MouseUp || armed != text) return false;
        e.Use();
        armed = null;
        Inputs++;
        unlock = Time.frameCount + 2;
        return true;
    }

    public Rect Area { get; private set; }
    public Vector2 Size { get; private set; }

    void Draw(Rect area)
    {
        Area = area;
        Size = new Vector2(Screen.width,Screen.height);
        label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        GUI.DrawTexture(new Rect(0,0,640,320),Texture2D.whiteTexture,ScaleMode.StretchToFill,false,0,Ink,0,0);
        if (failed || Lane.Current == null || Lane.Blocked)
        {
            Row(80,"STOPPED   /   " + Lane.Notice,18,Amber);
            var info = Lane.Recovery;
            if (info != null)
            {
                Row(126,$"{info.Order}    Gen {info.Generation}    Seq {info.Seq}",16,Color.white);
                Row(160,info.Digest,12,Mint);
            }
            return;
        }
        var s = Lane.Current.State;
        var g = s.Game;
        GUI.DrawTexture(new Rect(16,12,608,92),Texture2D.whiteTexture,ScaleMode.StretchToFill,false,0,Slate,0,8);
        Row(12,$"{g.Half.ToUpperInvariant()} {g.Inning}      /      {s.Phase}      /      SEQ {g.LastSeq}",15,Mint);
        Row(42,$"AWAY   {g.AwayRuns}     :     {g.HomeRuns}   HOME",26,Color.white);
        Row(72,$"{g.Outs} OUT      {g.Balls}-{g.Strikes}      /      {g.PitcherId}  vs  {g.BatterId}      /      {g.PitchNo} pitches",16,Color.white);
        Row(106,string.Join("      ",g.Bases.Select((b,i) => $"{i+1}B   " + (b == null ? "-" : b.PlayerId+"  ("+b.ResponsiblePitcherId+")"))),16,Mint);
        if (g.LastSeq >= 36)
        {
            Row(138,$"BAT {g.BatterId[0]}    /    FIELD {g.PitcherId[0]}    /    ORDER   A {g.AwaySlot}   B {g.HomeSlot}",16,Color.white);
            if (paused || reopen || !Lane.Ready)
                Row(194,paused ? "PAUSED" : reopen ? "OPENING ..." : Lane.Interrupted ? Lane.Notice : "SAVING ...",18,Amber);
            else
            {
                if (g.LastSeq == 36 || g.LastSeq == 39 && Lane.Current.Stage == "open")
                {
                    if (Button(16,190,"NEXT PITCH")) Lane.Pitch();
                }
                else if (Button(328,190,"REOPEN SAVE")) reopen = true;
                string detail = g.LastSeq == 39 ? "Side retired" : g.LastSeq == 40 ?
                    ((PitchEvent)s.Ledger.Last().Payload).Result : "Two outs";
                Row(254,$"{detail}    /    {Lane.Notice}    /    Gen {Lane.Current.Generation}",17,Mint);
            }
            if (Event.current.rawType == EventType.MouseUp && Event.current.button == 0) armed = null;
            return;
        }
        if (paused || !Lane.Ready)
        {
            Row(194,paused ? "PAUSED" : Lane.Interrupted ? Lane.Notice : "SAVING ...",18,Amber);
            return;
        }
        if (g.LastSeq == 13)
        {
            var w = MatchSession.Warnings(s,Selection);
            Row(140,(w.HasFlag(MatchWarning.Fatigue) ? "BP fatigue   " : "") +
                (w.HasFlag(MatchWarning.Candidate) ? "BR fatigue   " : "") +
                (w.HasFlag(MatchWarning.ScoringPosition) ? "Scoring position" : ""),16,Amber);
            if (Selection == null)
            {
                if (Button(16,190,"KEEP   BP")) Selection = "BP";
                if (Button(328,190,"CHANGE TO   BR")) Selection = "BR";
                Row(256,Lane.Notice,17,Mint);
            }
            else
            {
                Row(172,Selection == "BR" ? "Replace BP with BR?" : "Keep BP?",17,Color.white);
                if (Button(16,206,"CANCEL")) Selection = null;
                if (Button(328,252,"CONFIRM"))
                {
                    Lane.Decide(Selection == "BR" ? "BR" : null);
                    Selection = null;
                }
            }
        }
        else if (g.LastSeq == 15)
        {
            Row(144,"BP  >  BR     /     " + Lane.Notice,17,Color.white);
            if (Button(16,190,"NEXT PITCH")) Lane.Pitch();
        }
        else if (s.Ledger.Last().Payload is PlayEvent play && s.Ledger[15].Payload is PitchEvent p)
            Row(186,$"#{p.PitchNo}   {p.PitcherId}  to  {p.BatterId}    /    {p.Result}    /    {play.Kind.ToUpperInvariant()}",23,Mint);
        else Row(186,"BP retained     /     " + Lane.Notice,18,Mint);
        if (Event.current.rawType == EventType.MouseUp) armed = null;
    }
}
#endif
