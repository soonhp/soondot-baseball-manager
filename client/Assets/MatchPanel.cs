using UnityEngine;

// Preview only: neither choice submits a command or advances the game.
public sealed class SyntheticMatch
{
    public string Score => "AWAY    3     :     2    HOME";
    public string Inning => "TOP  7";
    public string Pitcher => "P01";
    public string Relief => "P02";
    public string Selection { get; private set; } = "Choose a pitcher";
    public void Keep() => Selection = "Keep  /  " + Pitcher;
    public void Change() => Selection = "Change  /  " + Relief;
}

public sealed class MatchPanel : MonoBehaviour
{
    public SyntheticMatch Preview { get; } = new SyntheticMatch();
    static readonly Color Mint = new Color32(92, 239, 191, 255);
    static readonly Color Ink = new Color32(10, 24, 39, 255);
    static readonly Color Slate = new Color32(30, 53, 75, 255);
    GUIStyle label;
#if UNITY_EDITOR_OSX
    public System.Action DrawSession, Pump;
    public int TestInset { get; set; }
    public Rect SessionArea { get; private set; }
    public System.Action<bool> Suspend;
    void Update() => Pump?.Invoke();
    void OnDisable() => Suspend?.Invoke(true);
    void OnEnable() => Suspend?.Invoke(false);
    void OnApplicationPause(bool paused) => Suspend?.Invoke(paused || !isActiveAndEnabled);
#endif

    public static Rect GuiArea(Rect safe, float height) =>
        new Rect(safe.x, height - safe.yMax, safe.width, safe.height);

    void OnGUI()
    {
        Rect area = GuiArea(Screen.safeArea, Screen.height);
#if UNITY_EDITOR_OSX
        if (TestInset > 0) area.xMin += area.width * 0.06f;
        if (TestInset < 0) area.xMax -= area.width * 0.06f;
        SessionArea = area;
#endif
        if (area.width <= 0 || area.height <= 0) return;
        float unit = Mathf.Min(area.width / 640f, area.height / 320f);
        GUI.BeginGroup(area);
        var old = GUI.matrix;
        GUI.matrix = old * Matrix4x4.TRS(
            new Vector3((area.width - 640 * unit) / 2, (area.height - 320 * unit) / 2),
            Quaternion.identity, new Vector3(unit, unit, 1));
        label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
#if UNITY_EDITOR_OSX
        if (DrawSession != null)
        {
            DrawSession();
            GUI.matrix = old;
            GUI.EndGroup();
            return;
        }
#endif
        Fill(new Rect(16, 14, 608, 120), Slate);
        Text(new Rect(20, 22, 600, 30), "EXHIBITION     /     " + Preview.Inning, 16, Mint);
        Text(new Rect(20, 49, 600, 72), Preview.Score, 36, Color.white);
        Text(new Rect(20, 144, 600, 32), "ON THE MOUND     " + Preview.Pitcher, 17, Color.white);
        if (Choice(16, "KEEP   " + Preview.Pitcher)) Preview.Keep();
        if (Choice(328, "CHANGE TO   " + Preview.Relief)) Preview.Change();
        Text(new Rect(16, 258, 608, 46), "PREVIEW ONLY     /     " + Preview.Selection, 17, Mint);
        GUI.matrix = old;
        GUI.EndGroup();
    }

    bool Choice(float x, string title)
    {
        var rect = new Rect(x, 186, 296, 62);
        bool pressed = GUI.Button(rect, title, GUIStyle.none);
        Fill(rect, Mint);
        Text(rect, title, 20, Ink);
        return pressed;
    }

    static void Fill(Rect rect, Color color) => GUI.DrawTexture(rect, Texture2D.whiteTexture,
        ScaleMode.StretchToFill, false, 0, color, 0, 8);

    void Text(Rect rect, string text, int size, Color color)
    {
        label.fontSize = size;
        label.normal.textColor = color;
        GUI.Label(rect, text, label);
    }
}
