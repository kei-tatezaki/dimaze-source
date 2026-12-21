using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 敵モーションの確認・時間の組み替え用（Claude 2026-10-25）。エディタ専用。
/// ・Render: プレハブにクリップを当てて、横と斜め前の連番を 1 枚に
/// ・Analyze: コマごとの「動きの量」（全骨の回転変化の合計、度）と、名前で指定した骨の位置
/// ・Retime: 姿勢はそのまま、時間の配分だけ組み替える（SwordMotionRemake.Seg と同じ書き方。ease に 10 を足すと姿勢を直接つなぐ）
/// </summary>
public static class EnemyMotionLab
{
    static readonly Vector3 Origin = new Vector3(0f, 520f, 0f);

    public static GameObject Spawn(string prefabPath, List<Object> temps, out GameObject animRoot)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        var go = (GameObject)Object.Instantiate(prefab);
        go.hideFlags = HideFlags.DontSave;
        go.name = "lab_enemy";
        temps.Add(go);
        go.transform.position = Origin;
        go.transform.rotation = Quaternion.identity;
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) if (mb != null) mb.enabled = false;
        // 複数の Animator（旧モデル／新モデル）があるときは、有効になっている方を使う
        Animator an = null;
        foreach (var a in go.GetComponentsInChildren<Animator>(true)) { if (an == null) an = a; if (a.gameObject.activeSelf && a.gameObject.activeInHierarchy) { an = a; break; } }
        animRoot = an != null ? an.gameObject : go;
        foreach (var a in go.GetComponentsInChildren<Animator>(true)) a.enabled = false;
        return go;
    }

    public static string Render(string prefabPath, string clipPath, string outJpg, int cell = 256, float step = 1f, float dist = 4.2f, float lookH = 0.9f)
        => Render(prefabPath, AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath), outJpg, cell, step, dist, lookH);

    public static string Render(string prefabPath, AnimationClip clip, string outJpg, int cell, float step, float dist, float lookH)
    {
        if (clip == null) return "no clip";
        var temps = new List<Object>();
        try
        {
            GameObject go = Spawn(prefabPath, temps, out GameObject root);
            var light = new GameObject("lab_light") { hideFlags = HideFlags.DontSave }; temps.Add(light);
            var l = light.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.6f; light.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
            var camGo = new GameObject("lab_cam") { hideFlags = HideFlags.DontSave }; temps.Add(camGo);
            var cam = camGo.AddComponent<Camera>(); cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.16f, 0.17f, 0.2f); cam.fieldOfView = 30f; cam.nearClipPlane = 0.05f;
            int frames = Mathf.RoundToInt(clip.length * clip.frameRate);
            var times = new List<float>();
            for (float f = 0; f <= frames + 0.001f; f += step) times.Add(f / clip.frameRate);
            Vector3[] camOffsets = { new Vector3(dist, lookH * 1.1f, 0f), new Vector3(-dist * 0.62f, lookH * 1.3f, dist * 0.76f) };
            int cols = times.Count;
            var sheet = new Texture2D(cell * cols, cell * camOffsets.Length, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cell, cell, 24);
            var tmp = new Texture2D(cell, cell, TextureFormat.RGB24, false);
            Vector3 look = Origin + Vector3.up * lookH;
            for (int v = 0; v < camOffsets.Length; v++)
            {
                cam.transform.position = look + camOffsets[v];
                cam.transform.LookAt(look);
                for (int i = 0; i < cols; i++)
                {
                    clip.SampleAnimation(root, times[i]);
                    go.transform.position = Origin; go.transform.rotation = Quaternion.identity;
                    cam.targetTexture = rt; cam.Render();
                    RenderTexture.active = rt; tmp.ReadPixels(new Rect(0, 0, cell, cell), 0, 0); tmp.Apply();
                    sheet.SetPixels(i * cell, (camOffsets.Length - 1 - v) * cell, cell, cell, tmp.GetPixels());
                }
            }
            RenderTexture.active = null; cam.targetTexture = null; sheet.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(outJpg));
            File.WriteAllBytes(outJpg, sheet.EncodeToJPG(85));
            Object.DestroyImmediate(sheet); Object.DestroyImmediate(tmp); rt.Release();
            return "ok frames=" + frames + " cells=" + cols;
        }
        finally { foreach (var o in temps) if (o != null) Object.DestroyImmediate(o); }
    }

    /// <summary>ゴロツキの噛みつき（2026-10-25）。溜め（頭を上げる）を 20 コマで深く・ゆっくり止め、21〜24 コマで一気に噛み、残りで戻る。全 36 コマ（元と同じ長さ）。</summary>
    public static string BuildGorotsukiBite()
    {
        string d = "Assets/_Project/RogueAI/Characters/Enemies/Gorotsuki/Model/Animations/";
        return Retime(d + "Gorotsuki_Bite.anim", d + "Gorotsuki_Bite_v2.anim", new[]
        {
            new SwordMotionRemake.Seg(20, 0f, 18f,  0f, 0.6f,  0f, 0f, 0f, 0f, 1),
            new SwordMotionRemake.Seg(4, 18f, 25f,  0.6f, 0f,  0f, 0f, 0f, 0f, 2),
            new SwordMotionRemake.Seg(12, 25f, 36f, 0f, 0f,   0f, 0f, 0f, 0f, 3),
        }, 0f);
    }

    /// <summary>
    /// ロード画面などの一枚絵用。プレハブを透明背景で 1 枚撮る（RGBA PNG）。clip を渡すとそのコマの姿勢で。
    /// camOffset は注視点からのカメラ位置（右・上・前）。yawDeg はモデルを回す角度。
    /// </summary>
    public static string RenderPortrait(string prefabPath, AnimationClip clip, float clipTime, string outPng, int size, Vector3 camOffset, float lookH, float fov, float yawDeg)
    {
        var temps = new List<Object>();
        try
        {
            GameObject go = Spawn(prefabPath, temps, out GameObject root);
            if (clip != null) clip.SampleAnimation(root, clipTime);
            go.transform.position = Origin; go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            var light = new GameObject("lab_light") { hideFlags = HideFlags.DontSave }; temps.Add(light);
            var l = light.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.6f; l.color = Color.white;
            var fillGo = new GameObject("lab_fill") { hideFlags = HideFlags.DontSave }; temps.Add(fillGo);
            var fill = fillGo.AddComponent<Light>(); fill.type = LightType.Directional; fill.intensity = 0.7f; fill.color = new Color(0.8f, 0.9f, 1f);
            var camGo = new GameObject("lab_cam") { hideFlags = HideFlags.DontSave }; temps.Add(camGo);
            var cam = camGo.AddComponent<Camera>(); cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0f, 0f, 0f, 0f); cam.fieldOfView = fov; cam.nearClipPlane = 0.05f; cam.allowHDR = false; cam.allowMSAA = false;
            Vector3 look = Origin + Vector3.up * lookH;
            cam.transform.position = look + camOffset; cam.transform.LookAt(look);
            // 主光はカメラの少し上・右から、補助光は左下から（顔が暗く沈まないように）
            light.transform.rotation = Quaternion.LookRotation((look - cam.transform.position).normalized) * Quaternion.Euler(25f, 30f, 0f);
            fillGo.transform.rotation = Quaternion.LookRotation((look - cam.transform.position).normalized) * Quaternion.Euler(-20f, -45f, 0f);
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32); rt.antiAliasing = 1;
            var tmp = new Texture2D(size, size, TextureFormat.RGBA32, false);
            cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt; tmp.ReadPixels(new Rect(0, 0, size, size), 0, 0); tmp.Apply();
            RenderTexture.active = null; cam.targetTexture = null;
            Directory.CreateDirectory(Path.GetDirectoryName(outPng));
            File.WriteAllBytes(outPng, tmp.EncodeToPNG());
            // 透明の割合（背景が抜けているか）
            var px = tmp.GetPixels32(); int clear = 0; foreach (var p in px) if (p.a < 8) clear++;
            Object.DestroyImmediate(tmp); rt.Release();
            return "ok transparent=" + (100f * clear / px.Length).ToString("F0") + "%";
        }
        finally { foreach (var o in temps) if (o != null) Object.DestroyImmediate(o); }
    }

    /// <summary>コマごと: 全骨の回転変化の合計（度）と、指定した骨のルート基準の位置（m）。boneName が空なら位置は出さない。</summary>
    public static string Analyze(string prefabPath, string clipPath, string boneName = "")
        => Analyze(prefabPath, AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath), boneName);

    public static string Analyze(string prefabPath, AnimationClip clip, string boneName)
    {
        if (clip == null) return "no clip";
        var temps = new List<Object>();
        try
        {
            GameObject go = Spawn(prefabPath, temps, out GameObject root);
            var ts = root.GetComponentsInChildren<Transform>(true);
            Transform bone = null;
            if (!string.IsNullOrEmpty(boneName)) foreach (var t in ts) if (t.name == boneName) { bone = t; break; }
            int frames = Mathf.RoundToInt(clip.length * clip.frameRate);
            var sb = new System.Text.StringBuilder();
            sb.Append(clip.name + " frames=" + frames + " fps=" + clip.frameRate + " len=" + clip.length.ToString("F3") + "\n");
            var prev = new Quaternion[ts.Length];
            Vector3 prevP = Vector3.zero;
            for (int f = 0; f <= frames; f++)
            {
                clip.SampleAnimation(root, f / clip.frameRate);
                go.transform.position = Origin; go.transform.rotation = Quaternion.identity;
                float sum = 0f;
                for (int i = 0; i < ts.Length; i++) { if (f > 0) sum += Quaternion.Angle(prev[i], ts[i].localRotation); prev[i] = ts[i].localRotation; }
                string extra = "";
                if (bone != null)
                {
                    Vector3 p = go.transform.InverseTransformPoint(bone.position);
                    float spd = f > 0 ? (p - prevP).magnitude : 0f; prevP = p;
                    extra = " " + bone.name + "=" + p.ToString("F2") + " spd=" + spd.ToString("F3");
                }
                sb.Append(f + ": " + sum.ToString("F0") + extra + "\n");
            }
            return sb.ToString();
        }
        finally { foreach (var o in temps) if (o != null) Object.DestroyImmediate(o); }
    }

    static float Ease(float u, int mode)
    {
        switch (mode) { case 1: return 1f - (1f - u) * (1f - u); case 2: return u * u; case 3: return u * u * (3f - 2f * u); default: return u; }
    }

    /// <summary>時間の組み替えだけ（姿勢の加工なし）。全カーブ（回転・位置・スケール・その他）を新しい時間軸でサンプルし直す。</summary>
    public static string Retime(string srcPath, string dstPath, SwordMotionRemake.Seg[] segs) => Retime(srcPath, dstPath, segs, 0f);

    /// <summary>
    /// refFrame を渡すと、Seg の ex（溜めの深さ）が効く: その姿勢からの差を (1+ex) 倍に延長する（全骨の回転と位置）。
    /// 例: 溜めで頭を上げる区間に ex 0.5 を入れると、頭が 1.5 倍上がる。
    /// </summary>
    public static string Retime(string srcPath, string dstPath, SwordMotionRemake.Seg[] segs, float refFrame)
        => Retime(AssetDatabase.LoadAssetAtPath<AnimationClip>(srcPath), dstPath, segs, refFrame);

    public static string Retime(AnimationClip src, string dstPath, SwordMotionRemake.Seg[] segs, float refFrame)
    {
        if (src == null) return "no src";
        float fps = src.frameRate;
        var samples = new List<float>();     // 元クリップのコマ
        var blends = new List<Vector3>();    // x=srcA y=srcB z=u（姿勢を直接つなぐとき）
        var exs = new List<float>();         // 溜めの深さ
        samples.Add(segs[0].srcA); blends.Add(new Vector3(-1f, -1f, 0f)); exs.Add(segs[0].exA);
        foreach (var s in segs)
        {
            bool poseBlend = s.ease >= 10;
            for (int i = 1; i <= s.frames; i++)
            {
                float u = Ease(i / (float)s.frames, poseBlend ? s.ease - 10 : s.ease);
                samples.Add(poseBlend ? s.srcA : Mathf.Lerp(s.srcA, s.srcB, u));
                blends.Add(poseBlend ? new Vector3(s.srcA, s.srcB, u) : new Vector3(-1f, -1f, 0f));
                exs.Add(Mathf.Lerp(s.exA, s.exB, u));
            }
        }
        var bindings = AnimationUtility.GetCurveBindings(src);
        var curves = new Dictionary<EditorCurveBinding, AnimationCurve>();
        foreach (var b in bindings) curves[b] = AnimationUtility.GetEditorCurve(src, b);
        var rotPaths = new Dictionary<string, EditorCurveBinding[]>();
        foreach (var b in bindings)
        {
            if (b.type != typeof(Transform) || !b.propertyName.StartsWith("m_LocalRotation.")) continue;
            if (!rotPaths.TryGetValue(b.path, out var arr)) rotPaths[b.path] = arr = new EditorCurveBinding[4];
            arr["xyzw".IndexOf(b.propertyName[b.propertyName.Length - 1])] = b;
        }
        int n = samples.Count;
        var outKeys = new Dictionary<EditorCurveBinding, Keyframe[]>();
        foreach (var b in bindings) outKeys[b] = new Keyframe[n];
        var prevQ = new Dictionary<string, Quaternion>();
        System.Func<EditorCurveBinding[], float, Quaternion> Q = (arr, t) => new Quaternion(curves[arr[0]].Evaluate(t), curves[arr[1]].Evaluate(t), curves[arr[2]].Evaluate(t), curves[arr[3]].Evaluate(t));
        for (int f = 0; f < n; f++)
        {
            float t = samples[f] / fps, time = f / fps;
            foreach (var b in bindings)
            {
                if (b.type == typeof(Transform) && b.propertyName.StartsWith("m_LocalRotation.")) continue;
                float v = curves[b].Evaluate(t);
                if (blends[f].x >= 0f) v = Mathf.Lerp(curves[b].Evaluate(blends[f].x / fps), curves[b].Evaluate(blends[f].y / fps), blends[f].z);
                if (exs[f] != 0f && b.type == typeof(Transform) && b.propertyName.StartsWith("m_LocalPosition."))
                    v = Mathf.LerpUnclamped(curves[b].Evaluate(refFrame / fps), v, 1f + exs[f]);
                outKeys[b][f] = new Keyframe(time, v);
            }
            foreach (var kv in rotPaths)
            {
                var arr = kv.Value;
                if (arr[0].propertyName == null || arr[3].propertyName == null) continue;
                Quaternion q = Q(arr, t);
                if (blends[f].x >= 0f) q = Quaternion.Slerp(Q(arr, blends[f].x / fps), Q(arr, blends[f].y / fps), blends[f].z);
                if (exs[f] != 0f) q = Quaternion.SlerpUnclamped(Q(arr, refFrame / fps), q, 1f + exs[f]);
                q.Normalize();
                if (prevQ.TryGetValue(kv.Key, out var pq) && Quaternion.Dot(pq, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                prevQ[kv.Key] = q;
                outKeys[arr[0]][f] = new Keyframe(time, q.x); outKeys[arr[1]][f] = new Keyframe(time, q.y);
                outKeys[arr[2]][f] = new Keyframe(time, q.z); outKeys[arr[3]][f] = new Keyframe(time, q.w);
            }
        }
        var dst = new AnimationClip { frameRate = fps, legacy = false };
        foreach (var b in bindings)
        {
            var c = new AnimationCurve(outKeys[b]);
            for (int i = 0; i < c.length; i++) { AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.Linear); AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.Linear); }
            AnimationUtility.SetEditorCurve(dst, b, c);
        }
        AnimationUtility.SetAnimationClipSettings(dst, AnimationUtility.GetAnimationClipSettings(src));
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(dstPath);
        if (existing != null) { EditorUtility.CopySerialized(dst, existing); existing.name = Path.GetFileNameWithoutExtension(dstPath); EditorUtility.SetDirty(existing); }
        else AssetDatabase.CreateAsset(dst, dstPath);
        AssetDatabase.SaveAssets();
        return Path.GetFileNameWithoutExtension(dstPath) + " frames=" + (n - 1) + " len=" + ((n - 1) / fps).ToString("F3");
    }
}
