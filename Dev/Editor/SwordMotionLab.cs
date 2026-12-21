using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 剣モーションの作り直し用（Claude 2026-10-25）。エディタ専用。
/// ・Render: クリップをコマごとに主人公モデルへ当てて、横と斜め前から撮った連番を 1 枚の画像にまとめる
/// 一時オブジェクトは DontSave で作って最後に消すので、シーンには何も残らない。
/// </summary>
public static class SwordMotionLab
{
    public const string HeroPath = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Models/hero.fbx";
    public const string SwordGuid = "0ec2b7eb2a3db4d4d93f0e5e278c9a1f";
    public static Vector3 SwordEuler = new Vector3(7f, 26f, 273f);
    public static float SwordScale = 0.5f;
    public static string LastInfo = "";
    static readonly Vector3 Origin = new Vector3(0f, 500f, 0f);

    public static string Render(string clipPath, string outPng, int cell = 256, float step = 1f)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        if (clip == null) return "no clip " + clipPath;
        var temps = new List<Object>();
        try
        {
            GameObject rig = SpawnRig(temps);
            var light = new GameObject("lab_light") { hideFlags = HideFlags.DontSave };
            temps.Add(light);
            var l = light.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = 1.6f;
            light.transform.rotation = Quaternion.Euler(40f, -30f, 0f);

            var camGo = new GameObject("lab_cam") { hideFlags = HideFlags.DontSave };
            temps.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.17f, 0.2f);
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.05f;

            int frames = Mathf.RoundToInt(clip.length * clip.frameRate);
            var times = new List<float>();
            for (float f = 0; f <= frames + 0.001f; f += step) times.Add(f / clip.frameRate);

            // 横（右から）と 斜め前（左前）
            Vector3[] camOffsets = { new Vector3(4.2f, 1.0f, 0f), new Vector3(-2.6f, 1.2f, 3.2f) };
            int cols = times.Count;
            var sheet = new Texture2D(cell * cols, cell * camOffsets.Length, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cell, cell, 24);
            var tmp = new Texture2D(cell, cell, TextureFormat.RGB24, false);
            Vector3 look = Origin + Vector3.up * 0.95f;
            for (int v = 0; v < camOffsets.Length; v++)
            {
                cam.transform.position = look + camOffsets[v];
                cam.transform.LookAt(look);
                for (int i = 0; i < cols; i++)
                {
                    clip.SampleAnimation(rig, times[i]);
                    rig.transform.position = Origin;
                    rig.transform.rotation = Quaternion.identity;
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    tmp.ReadPixels(new Rect(0, 0, cell, cell), 0, 0);
                    tmp.Apply();
                    sheet.SetPixels(i * cell, (camOffsets.Length - 1 - v) * cell, cell, cell, tmp.GetPixels());
                }
            }
            RenderTexture.active = null;
            cam.targetTexture = null;
            sheet.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(outPng));
            File.WriteAllBytes(outPng, sheet.EncodeToJPG(85));
            Object.DestroyImmediate(sheet);
            Object.DestroyImmediate(tmp);
            rt.Release();
            return "ok frames=" + frames + " cells=" + cols;
        }
        finally
        {
            foreach (var o in temps) if (o != null) Object.DestroyImmediate(o);
        }
    }

    /// <summary>
    /// コマごとの数値: 剣先の速さ（m/コマ）、剣先の体まわりの角度、胸と腰の向き（ヨー）、腰の高さ、前後の重心。
    /// </summary>
    public static string Analyze(string clipPath)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        if (clip == null) return "no clip";
        var temps = new List<Object>();
        try
        {
            GameObject rig = SpawnRig(temps);
            Transform hand = FindDeep(rig.transform, "hand.R");
            Transform chest = FindDeep(rig.transform, "chest");
            Transform hips = FindDeep(rig.transform, "hips.002") ?? FindDeep(rig.transform, "torsoControl");
            Transform head = FindDeep(rig.transform, "head");
            Transform footL = FindDeep(rig.transform, "foot.L");
            Transform footR = FindDeep(rig.transform, "foot.R");
            Renderer sword = hand != null ? hand.GetComponentInChildren<Renderer>() : null;
            int frames = Mathf.RoundToInt(clip.length * clip.frameRate);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("f\ttipSpd\ttipAng\tchestYaw\thipsYaw\thipsY\thipsZ\theadZ\tfootLz\tfootRz");
            Vector3 prevTip = Vector3.zero;
            // 剣先 = 剣のメッシュの頂点のうち手から一番遠い点。手の空間で一度だけ求めて、以後は手に固定して追う
            // （箱の角で近似すると、剣の向きで一番遠い角が入れ替わって速さが跳ねる）
            Vector3 tipInHand = Vector3.zero;
            bool hasTip = false;
            if (sword != null)
            {
                clip.SampleAnimation(rig, 0f);
                var mf = sword.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : (sword is SkinnedMeshRenderer smr ? smr.sharedMesh : null);
                if (mesh != null)
                {
                    float best = -1f;
                    foreach (var v in mesh.vertices)
                    {
                        Vector3 w = sword.transform.TransformPoint(v);
                        float d = (w - hand.position).sqrMagnitude;
                        if (d > best) { best = d; tipInHand = hand.InverseTransformPoint(w); }
                    }
                    hasTip = true;
                }
            }
            for (int f = 0; f <= frames; f++)
            {
                clip.SampleAnimation(rig, f / clip.frameRate);
                rig.transform.position = Origin;
                rig.transform.rotation = Quaternion.identity;
                Vector3 tip = hand.position;
                if (hasTip) tip = hand.TransformPoint(tipInHand);
                else if (sword != null)
                {
                    // 手から一番遠い角 = 剣先
                    Bounds b = sword.bounds;
                    float best = -1f;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, ((i & 4) >> 1) - 1));
                        float d = (c - hand.position).sqrMagnitude;
                        if (d > best) { best = d; tip = c; }
                    }
                }
                Vector3 rel = tip - Origin;
                float spd = f == 0 ? 0f : (tip - prevTip).magnitude;
                prevTip = tip;
                float ang = Mathf.Atan2(rel.x, rel.z) * Mathf.Rad2Deg;
                float cy = chest != null ? chest.eulerAngles.y : 0f;
                float hy = hips != null ? hips.eulerAngles.y : 0f;
                sb.AppendFormat("{0}\t{1:F3}\t{2:F0}\t{3:F0}\t{4:F0}\t{5:F3}\t{6:F3}\t{7:F3}\t{8:F3}\t{9:F3}\n", f, spd, ang, cy, hy,
                    hips != null ? hips.position.y - Origin.y : 0f, hips != null ? hips.position.z - Origin.z : 0f,
                    head != null ? head.position.z - Origin.z : 0f,
                    footL != null ? footL.position.z - Origin.z : 0f, footR != null ? footR.position.z - Origin.z : 0f);
            }
            return sb.ToString();
        }
        finally
        {
            foreach (var o in temps) if (o != null) Object.DestroyImmediate(o);
        }
    }

    public static GameObject SpawnRig(List<Object> temps)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPath);
        var rig = (GameObject)Object.Instantiate(prefab);
        rig.hideFlags = HideFlags.DontSave;
        rig.name = "lab_hero";
        temps.Add(rig);
        rig.transform.position = Origin;
        var anim = rig.GetComponent<Animator>();
        if (anim != null) anim.enabled = false;

        Transform hand = FindDeep(rig.transform, "hand.R");
        var swordPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(SwordGuid));
        if (hand != null && swordPrefab != null)
        {
            var sword = (GameObject)Object.Instantiate(swordPrefab, hand);
            sword.hideFlags = HideFlags.DontSave;
            sword.transform.localPosition = Vector3.zero;
            sword.transform.localRotation = Quaternion.Euler(SwordEuler);
            // 手の骨の拡大率を打ち消して、世界での大きさを SwordScale にする
            float hs = Mathf.Max(1e-5f, hand.lossyScale.x);
            sword.transform.localScale = Vector3.one * (SwordScale / hs);
            LastInfo = "handLossy=" + hand.lossyScale + " rigScale=" + rig.transform.lossyScale;
            foreach (var mb in sword.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
        }
        return rig;
    }

    public static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t)
        {
            var r = FindDeep(c, name);
            if (r != null) return r;
        }
        return null;
    }
}
