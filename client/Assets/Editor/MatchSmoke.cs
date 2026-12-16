using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class MatchSmoke
{
    public static void Run()
    {
        const string path = "Assets/Match.unity";
        if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(path))
            throw new System.Exception("Missing match scene");
        EditorSceneManager.OpenScene(path);
        SessionState.SetBool("MatchSmoke.Active", true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Resume()
    {
        if (SessionState.GetBool("MatchSmoke.Active", false))
            EditorApplication.update += Check;
    }

    static int stage;
    static void Check()
    {
        if (!EditorApplication.isPlaying || Time.frameCount < 12) return;
        try
        {
            var match = Object.FindAnyObjectByType<MatchPanel>().Preview;
            if (MatchPanel.GuiArea(new Rect(47, 21, 750, 369), 390) != new Rect(47, 0, 750, 369)
                || match.Score != "AWAY    3     :     2    HOME" || match.Inning != "TOP  7"
                || PlayerSettings.iOS.targetDevice != iOSTargetDevice.iPhoneOnly
                || PlayerSettings.allowedAutorotateToPortrait || PlayerSettings.allowedAutorotateToPortraitUpsideDown
                || !PlayerSettings.allowedAutorotateToLandscapeLeft || !PlayerSettings.allowedAutorotateToLandscapeRight)
                throw new System.Exception("Invalid match or phone settings");
            if (stage == 0)
            {
                if (match.Selection != "Choose a pitcher") throw new System.Exception("Initial choice");
                match.Keep();
                if (match.Selection != "Keep  /  P01") throw new System.Exception("Keep");
                match.Change();
                stage = Time.frameCount + 8;
                return;
            }
            if (Time.frameCount < stage) return;
            if (match.Selection != "Change  /  P02" || match.Pitcher != "P01") throw new System.Exception("Change");
            if (!Application.isBatchMode)
            {
                if (stage > 0)
                {
                    ScreenCapture.CaptureScreenshot("preview.png");
                    stage = -1;
                    return;
                }
                if (!System.IO.File.Exists("preview.png") && Time.frameCount < 300) return;
                if (!System.IO.File.Exists("preview.png")) throw new System.Exception("Capture failed");
            }
            Debug.Log($"PASS Match preview {Screen.width}x{Screen.height}, frame {Time.frameCount}");
            Finish(0);
        }
        catch (System.Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    static void Finish(int code)
    {
        SessionState.EraseBool("MatchSmoke.Active");
        EditorApplication.update -= Check;
        EditorApplication.Exit(code);
    }
}