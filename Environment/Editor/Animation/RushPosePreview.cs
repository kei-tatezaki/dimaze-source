#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 突進の姿勢（RushPoseBuilder.PoseDef）を、Play せずに横・斜め前・後ろの 3 方向から絵にする（2026-11-19）。
/// 姿勢はテキストから読む: 1 行 = 「名前 項目=値 項目=x,y,z ...」。名前が idle なら待機のまま。
/// 項目を書かなければ RushPoseBuilder.Thrust の値。行頭 # は無視。
/// </summary>
public static class RushPosePreview
{
    const string PlayerPrefab = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";
    const string IdlePath = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/hero_idle.anim";

    public static bool TryParseLine(string line, out string name, out RushPoseBuilder.PoseDef pose)
    {
        name = null; pose = RushPoseBuilder.Thrust;   // 書かない項目は突きの値
        if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#")) return false;
        string[] parts = line.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
        name = parts[0];
        object boxed = pose;
        for (int i = 1; i < parts.Length; i++)
        {
            int eq = parts[i].IndexOf('=');
            if (eq <= 0) continue;
            var f = typeof(RushPoseBuilder.PoseDef).GetField(parts[i].Substring(0, eq));
            if (f == null) { Debug.LogWarning("[RushPosePreview] 知らない項目: " + parts[i]); continue; }
            string[] v = parts[i].Substring(eq + 1).Split(',');
            if (f.FieldType == typeof(float)) f.SetValue(boxed, float.Parse(v[0], CultureInfo.InvariantCulture));
            else if (v.Length == 3) f.SetValue(boxed, new Vector3(
                float.Parse(v[0], CultureInfo.InvariantCulture), float.Parse(v[1], CultureInfo.InvariantCulture), float.Parse(v[2], CultureInfo.InvariantCulture)));
        }
        pose = (RushPoseBuilder.PoseDef)boxed;
        return true;
    }

    public static List<KeyValuePair<string, RushPoseBuilder.PoseDef>> ParseFile(string path)
    {
        var list = new List<KeyValuePair<string, RushPoseBuilder.PoseDef>>();
        foreach (string line in File.ReadAllLines(path))
            if (TryParseLine(line, out string n, out RushPoseBuilder.PoseDef p)) list.Add(new KeyValuePair<string, RushPoseBuilder.PoseDef>(n, p));
        return list;
    }

    /// <summary>姿勢ごとに 1 行（横・斜め前・後ろ）の絵を 1 枚の PNG にして書く。</summary>
    public static string Render(string posesFile, string outPng, int cell = 400)
    {
        if (EditorApplication.isPlaying) return "playing";
        var poses = ParseFile(posesFile);
        if (poses.Count == 0) return "no poses";
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        if (pf == null || idle == null) return "missing prefab/idle";
        Scene scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var lightGo = new GameObject("L"); SceneManager.MoveGameObjectToScene(lightGo, scene);
            var li = lightGo.AddComponent<Light>(); li.type = LightType.Directional; li.intensity = 1.3f;
            lightGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
            var camGo = new GameObject("C"); SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>(); cam.scene = scene; cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.57f, 0.6f);
            cam.orthographic = true; cam.orthographicSize = 1.15f; cam.nearClipPlane = 0.1f; cam.farClipPlane = 30f;
            // 床の線（足が浮いていないかを見る）
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); SceneManager.MoveGameObjectToScene(floor, scene);
            floor.transform.position = new Vector3(0f, -0.01f, 0f); floor.transform.localScale = new Vector3(4f, 0.02f, 4f);
            var sheet = new Texture2D(cell * 3, cell * poses.Count, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cell, cell, 24); cam.targetTexture = rt;
            Vector3[] cp = { new Vector3(6f, 0.95f, 0.2f), new Vector3(-3.5f, 1.6f, 4.5f), new Vector3(0.6f, 2.3f, -5.5f) };
            for (int i = 0; i < poses.Count; i++)
            {
                var go = (GameObject)Object.Instantiate(pf); SceneManager.MoveGameObjectToScene(go, scene);
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) if (mb) mb.enabled = false;
                var an = go.GetComponentInChildren<Animator>(true); Transform root = an != null ? an.transform : go.transform;
                go.transform.position = Vector3.zero; root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                RushPoseBuilder.AttachMockSword(root);
                Transform arm = null, handR = null;
                foreach (var t in root.GetComponentsInChildren<Transform>(true)) { if (t.name == "heroArmature") arm = t; if (t.name == "hand.R") handR = t; }
                Transform pr = arm != null && arm.parent != null ? arm.parent : root;
                idle.SampleAnimation(pr.gameObject, 0f);
                Vector3 blade = RushPoseBuilder.BladeLocalAxis(handR);
                if (poses[i].Key != "idle") RushPoseBuilder.Apply(root, poses[i].Value, blade);
                for (int v = 0; v < 3; v++)
                {
                    camGo.transform.position = cp[v]; camGo.transform.LookAt(new Vector3(0f, 0.85f, 0.2f));
                    cam.Render(); RenderTexture.active = rt;
                    var tex = new Texture2D(cell, cell, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, cell, cell), 0, 0); tex.Apply();
                    sheet.SetPixels(v * cell, (poses.Count - 1 - i) * cell, cell, cell, tex.GetPixels());
                    Object.DestroyImmediate(tex);
                }
                RenderTexture.active = null;
                Object.DestroyImmediate(go);
            }
            sheet.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(outPng));
            File.WriteAllBytes(outPng, outPng.EndsWith(".jpg") ? sheet.EncodeToJPG(88) : sheet.EncodeToPNG());
            cam.targetTexture = null; rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(sheet);
            var names = new List<string>(); foreach (var p in poses) names.Add(p.Key);
            return "ok " + string.Join(",", names);
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }
}
#endif
