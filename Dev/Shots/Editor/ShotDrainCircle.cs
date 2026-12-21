#if UNITY_EDITOR
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 2026-10-18 v0.9.7 バナー「吸って、覚えろ。」用の撮影。
/// シーン Dev/Shots/Shot_DrainCircle.unity の Shot_Player / Shot_Wizard をアニメの 1 コマで止め、
/// ウィザードの魔法陣と主人公のドレインホールを置いて、カメラで PNG に書き出す（エディタ専用・ゲームには入らない）。
/// </summary>
public static class ShotDrainCircle
{
    public static float PlayerClipTime = 0.4f;
    public static float WizardClipTime = 0.5f;
    public static Vector3 CamPos = new Vector3(3.2f, 1.6f, -6.2f);
    public static Vector3 CamLook = new Vector3(0f, 1.2f, 1.5f);
    public static float Fov = 40f;
    public static float VortexSize = 1f;
    public static float VortexReach = 0f;
    public static Vector3 CircleOffset = new Vector3(0f, 1.35f, -0.9f); // ウィザードの足元からの位置（ワールド）
    public static float CircleSize = 1f;
    public static string PlayerClipPath = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/hero_spellCastB.anim";
    public static string WizardClipName = "wizard_attack";
    public static string HandBone = "hand.R";
    public static Vector3 HandOffset = Vector3.zero;
    public static float CircleSimSeconds = 1.2f;
    public static bool KeepVortex = true;

    public static string Render(string outPath, int width = 1920, int height = 1080)
    {
        var pl = GameObject.Find("Shot_Player");
        var wz = GameObject.Find("Shot_Wizard");
        if (pl == null || wz == null)
            return "no actors";

        foreach (var c in pl.GetComponentsInChildren<Canvas>(true)) c.gameObject.SetActive(false);
        foreach (var c in wz.GetComponentsInChildren<Canvas>(true)) c.gameObject.SetActive(false);

        var pClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(PlayerClipPath);
        AnimationClip wClip = null;
        var wAnim = wz.GetComponentInChildren<Animator>(true);
        if (wAnim != null && wAnim.runtimeAnimatorController != null)
            foreach (var c in wAnim.runtimeAnimatorController.animationClips)
                if (c != null && c.name == WizardClipName) wClip = c;

        string log = "";
        try
        {
            // アニメを 1 コマに固定（シーンに書き込まれたまま残る）
            if (pClip != null) pClip.SampleAnimation(pl.GetComponentInChildren<Animator>(true).gameObject, PlayerClipTime);
            if (wClip != null) wClip.SampleAnimation(wAnim.gameObject, WizardClipTime);

            // 魔法陣
            var style = AssetDatabase.LoadAssetAtPath<MagicCircleStyle>("Assets/_Project/RogueAI/Combat/VFX/MagicCircle/Styles/MagicCircle_Fire.asset");
            // 前の試し撮りの魔法陣を消して、毎回作り直す（1 つだけにする）
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && t.parent == null && (t.name == "MagicCircle" || t.name == "Shot_MagicCircle")) Object.DestroyImmediate(t.gameObject);
            var oldCtl = wz.GetComponent<MagicCircleController>();
            if (oldCtl != null) Object.DestroyImmediate(oldCtl);
            var ctl = MagicCircleController.For(wz.transform);
            ctl.FadeNearCrosshair = false;
            ctl.Show(style, null, null, true, 999f);
            Vector3 circlePos = wz.transform.position + CircleOffset;
            Vector3 toPlayer = (pl.transform.position + Vector3.up * 1.2f) - circlePos;
            ctl.SetSizeMultiplier(CircleSize, true);
            ctl.SetFixedPose(circlePos, toPlayer);
            ctl.SetCharge(1f);
            for (int i = 0; i < 90; i++) { ctl.SetFixedPose(circlePos, toPlayer); ctl.Tick(1f / 60f); }
            // エディタでは粒子が進まないので、進めておく
            var circleRoot = typeof(MagicCircleController).GetField("_root", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ctl) as GameObject;
            if (circleRoot != null)
            {
                circleRoot.name = "Shot_MagicCircle";
                foreach (var ps in circleRoot.GetComponentsInChildren<ParticleSystem>(true))
                    if (ps.main.loop) ps.Simulate(CircleSimSeconds, false, true);
            }

            // ドレインホール
            var skill = pl.GetComponentInChildren<PlayerDrainHoleSkill>(true);
            Transform handT = null;
            foreach (var tr in pl.GetComponentsInChildren<Transform>(true)) if (tr.name == HandBone) handT = tr;
            Vector3 hand = (handT != null ? handT.position : pl.transform.position + Vector3.up * 1.2f) + HandOffset;
            Vector3 fwd = circlePos - hand;
            // 前の試し撮りで残った渦を消す（1 つだけにする）
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && t.parent == null && t.name == "DrainHole_Ritual") Object.DestroyImmediate(t.gameObject);
            skill.BeginPuppetVortex();
            for (int i = 0; i < 20; i++) skill.SetPuppetVortex(hand, fwd, VortexSize, 1f, 1f, VortexReach);
            log = "hand=" + hand + " circle=" + circlePos;

            // カメラ
            var camGo = GameObject.Find("Shot_Camera");
            if (camGo == null)
            {
                camGo = new GameObject("Shot_Camera");
                var cam0 = camGo.AddComponent<Camera>();
                var data = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                data.renderPostProcessing = true;
                data.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            }
            var cam = camGo.GetComponent<Camera>();
            cam.transform.position = CamPos;
            cam.transform.LookAt(CamLook);
            cam.fieldOfView = Fov;
            cam.nearClipPlane = 0.05f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            rt.Release();
            if (!KeepVortex) skill.EndPuppetVortex();
        }
        finally
        {
            // nothing
        }
        return "ok " + log;
    }
}
#endif
