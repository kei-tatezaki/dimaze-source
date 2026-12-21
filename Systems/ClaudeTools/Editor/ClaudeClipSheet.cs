#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Claude の確認用（2026-11-06）: 再生しないで、プレハブにアニメーションクリップを当てて、
/// 決まったコマを複数の方向から撮り、1 枚の一覧画像（行＝方向、列＝コマ）にする。
/// プレビュー用の別シーンで撮るので、開いているシーンは変わらない。ゲームには入らない（エディタのみ）。
/// </summary>
public static class ClaudeClipSheet
{
    public static string LastInfo = "";

    /// <summary>
    /// prefabPath のプレハブに clip を当て、frames（秒）を views（キャラの正面からの水平角・度。0＝正面、90＝キャラの左、180＝後ろ）から撮る。
    /// outPng に保存する。cell は 1 コマの大きさ（px）。
    /// </summary>
    public static bool Render(string prefabPath, AnimationClip clip, float[] times, float[] views, string outPng,
        int cellW = 300, int cellH = 340, float pitchDeg = 8f, float zoom = 1f, Vector3? focusOffset = null)
    {
        LastInfo = "";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null || clip == null) { LastInfo = "prefab/clip null"; return false; }
        Scene scene = EditorSceneManager.NewPreviewScene();
        GameObject go = null, lightGo = null, camGo = null;
        RenderTexture rt = null;
        try
        {
            go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            // 実行時だけ付く物は無いので、そのまま。粒子は止める
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true)) ps.gameObject.SetActive(false);
            var anim = go.GetComponentInChildren<Animator>(true);
            GameObject animGo = anim != null ? anim.gameObject : go;
            if (anim != null) anim.enabled = false;

            lightGo = new GameObject("ClaudeSheetLight");
            SceneManager.MoveGameObjectToScene(lightGo, scene);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            light.color = Color.white;
            lightGo.transform.rotation = Quaternion.Euler(40f, 150f, 0f);

            camGo = new GameObject("ClaudeSheetCam");
            SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.22f, 0.24f, 0.28f, 1f);
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 200f;
            cam.enabled = false;
            rt = new RenderTexture(cellW, cellH, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            cam.targetTexture = rt;

            var proxies = MakeSkinProxies(go, scene);
            // 構えの大きさから撮る距離を決める（コマ 0 で測る）
            clip.SampleAnimation(animGo, 0f);
            Bounds b0 = MeasureBounds(go);
            float h = Mathf.Max(1f, b0.size.y);
            Vector3 focus0 = new Vector3(0f, b0.center.y, 0f) + (focusOffset ?? Vector3.zero);
            float dist = (h * 0.62f) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(0.2f, zoom);

            int cols = times.Length, rows = views.Length;
            var sheet = new Texture2D(cols * cellW, rows * cellH, TextureFormat.RGB24, false);
            var read = new Texture2D(cellW, cellH, TextureFormat.RGB24, false);
            for (int c = 0; c < cols; c++)
            {
                clip.SampleAnimation(animGo, Mathf.Clamp(times[c], 0f, clip.length));
                UpdateSkinProxies(proxies);
                for (int r = 0; r < rows; r++)
                {
                    float yaw = views[r];
                    // キャラは +Z を向く。yaw 0 ＝ 正面（カメラは +Z 側からキャラを見る）
                    Vector3 dir = Quaternion.Euler(-pitchDeg, yaw + 180f, 0f) * Vector3.forward;   // カメラの向き
                    Vector3 focus = focus0;
                    camGo.transform.position = focus - dir * dist;
                    camGo.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                    cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0, 0, cellW, cellH), 0, 0);
                    read.Apply();
                    RenderTexture.active = prev;
                    sheet.SetPixels(c * cellW, (rows - 1 - r) * cellH, cellW, cellH, read.GetPixels());
                }
            }
            sheet.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(outPng));
            File.WriteAllBytes(outPng, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
            Object.DestroyImmediate(read);
            LastInfo = $"ok {cols}x{rows} h={h:0.00} dist={dist:0.00} len={clip.length:0.00}";
            return true;
        }
        finally
        {
            if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); }
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    /// <summary>アニメーターの 1 手順。state を fade 秒で始めて hold 秒進める。setup で引数（Speed など）を入れる。</summary>
    public struct Step
    {
        public string state; public float fade; public float hold; public float startNorm; public System.Action<Animator> setup; public string label;
        public Step(string state, float fade, float hold, System.Action<Animator> setup = null, float startNorm = 0f, string label = null)
        { this.state = state; this.fade = fade; this.hold = hold; this.setup = setup; this.startNorm = startNorm; this.label = label ?? state; }
    }

    /// <summary>
    /// 実際のアニメーター（遷移も含む）を 1/fps 秒ずつ進めて、1 方向から毎コマ PNG に撮る（再生しない）。
    /// state が null の手順は、ステートを変えずに hold 秒だけ進める（setup で引数だけ変えるとき）。
    /// 戻り値は撮ったコマ数。各コマの手順名は LastInfo に「コマ:名前」で入る。
    /// </summary>
    public static int RenderAnimator(string prefabPath, Step[] steps, string outDir, float viewYaw = 30f, int w = 640, int h = 480, float fps = 30f, float zoom = 1f, float pitchDeg = 8f)
    {
        LastInfo = "";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) return 0;
        Directory.CreateDirectory(outDir);
        Scene scene = EditorSceneManager.NewPreviewScene();
        RenderTexture rt = null;
        int n = 0;
        try
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true)) ps.gameObject.SetActive(false);
            var anim = go.GetComponentInChildren<Animator>(true);
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.Rebind();
            anim.Update(0f);

            var lightGo = new GameObject("L"); SceneManager.MoveGameObjectToScene(lightGo, scene);
            var light = lightGo.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.4f; lightGo.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
            var camGo = new GameObject("C"); SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>(); cam.scene = scene; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.22f, 0.24f, 0.28f, 1f);
            cam.fieldOfView = 30f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 200f; cam.enabled = false;
            rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            Bounds b0 = MeasureBounds(go);
            float hh = Mathf.Max(1f, b0.size.y);
            Vector3 focus = new Vector3(0f, b0.center.y, 0f);
            float dist = (hh * 0.75f) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(0.2f, zoom);
            Vector3 dir = Quaternion.Euler(-pitchDeg, viewYaw + 180f, 0f) * Vector3.forward;
            camGo.transform.position = focus - dir * dist; camGo.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            var read = new Texture2D(w, h, TextureFormat.RGB24, false);
            var proxies = MakeSkinProxies(go, scene);
            float dt = 1f / fps;
            var sb = new System.Text.StringBuilder();
            foreach (var s in steps)
            {
                s.setup?.Invoke(anim);
                if (!string.IsNullOrEmpty(s.state)) anim.CrossFadeInFixedTime(s.state, s.fade, 0, s.startNorm * 0f);
                if (!string.IsNullOrEmpty(s.state) && s.startNorm > 0f) anim.CrossFade(s.state, s.fade, 0, s.startNorm);
                sb.Append(n).Append(':').Append(s.label).Append(' ');
                int frames = Mathf.Max(1, Mathf.RoundToInt(s.hold * fps));
                for (int i = 0; i < frames; i++)
                {
                    anim.Update(dt);
                    UpdateSkinProxies(proxies);
                    cam.Render();
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0, 0, w, h), 0, 0); read.Apply(); RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(outDir, $"a_{n:0000}.png"), read.EncodeToPNG());
                    n++;
                }
            }
            Object.DestroyImmediate(read);
            LastInfo = sb.ToString();
        }
        finally
        {
            if (rt != null) { rt.Release(); Object.DestroyImmediate(rt); }
            EditorSceneManager.ClosePreviewScene(scene);
        }
        return n;
    }

    // プレビュー用シーン（再生していない）ではスキンメッシュの変形が描画に反映されないことがある（剣だけ動いて体が止まって見える）。
    // そこで毎コマ BakeMesh した形を、普通のメッシュとして代わりに描く。
    sealed class SkinProxy { public SkinnedMeshRenderer smr; public Transform t; public Mesh mesh; }
    static List<SkinProxy> MakeSkinProxies(GameObject go, Scene scene)
    {
        var list = new List<SkinProxy>();
        foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!smr.enabled || !smr.gameObject.activeInHierarchy) continue;
            var pgo = new GameObject("SkinProxy_" + smr.name);
            SceneManager.MoveGameObjectToScene(pgo, scene);
            var mesh = new Mesh();
            pgo.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = pgo.AddComponent<MeshRenderer>();
            mr.sharedMaterials = smr.sharedMaterials;
            smr.forceRenderingOff = true;
            list.Add(new SkinProxy { smr = smr, t = pgo.transform, mesh = mesh });
        }
        return list;
    }
    static void UpdateSkinProxies(List<SkinProxy> list)
    {
        foreach (var p in list)
        {
            p.smr.BakeMesh(p.mesh, false);   // false: 大きさは掛かった状態・向きは描画物のローカル（実測で確認）
            p.mesh.RecalculateBounds();
            p.t.SetPositionAndRotation(p.smr.transform.position, p.smr.transform.rotation);
            p.t.localScale = Vector3.one;
        }
    }

    static Bounds MeasureBounds(GameObject go)
    {
        bool has = false;
        Bounds b = new Bounds(go.transform.position, Vector3.one);
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        return b;
    }

    /// <summary>FBX やアセットの中から名前でクリップを探す。</summary>
    public static AnimationClip FindClip(string assetPath, string clipName)
    {
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(assetPath))
            if (o is AnimationClip ac && !ac.name.StartsWith("__preview__") && (clipName == null || ac.name == clipName))
                return ac;
        return null;
    }

    /// <summary>len 秒を n 等分した時刻。</summary>
    public static float[] Even(float len, int n)
    {
        var t = new float[n];
        for (int i = 0; i < n; i++) t[i] = n <= 1 ? 0f : len * i / (n - 1);
        return t;
    }
}
#endif
