#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// 壁の裂け目（外の景色が見える割れ目）の素材一式を作るエディタ専用ツール。
/// Tools > Dungeon > Wall Crack > Build Assets
///
/// 作るもの（すべて Environment/Nature/WallCrack/ 以下）:
///   Outside_Cubemap.asset  … タイトル画面の世界（紫の空・雲・空の門）を塔の中から見た景色（その場で 6 方向をレンダリングして焼く）
///   Crack_*.asset          … 割れ目のメッシュ（縁の岩・外の景色の面・光の筋）
///   M_*.mat                … 材質
///   P_WallCrack_*.prefab   … 完成品。WindOpening・風の音・光・ほこりがプレハブそのものに付いている
///
/// 割れ目のプレハブは「壁の表面に貼る」作り。壁に穴は開けない
/// （外の景色は見る向きでキューブマップを引くので、奥行きがあるように見える）。
/// ローカル +Z が部屋の内側、原点が壁の表面。
/// </summary>
public static class WallCrackBuilder
{
    const string Root = "Assets/_Project/RogueAI/Environment/Nature/WallCrack";
    const string WindClipPath = "Assets/_Project/RogueAI/Audio/Ambience/Dungeon/Props/Amb_Wind_Crack_Loop.wav";
    const string MixerPath = "Assets/_Project/RogueAI/Resources/Audio/GameAudioMixer.mixer";
    const string TreeFolder = "Assets/_Project/RogueAI/Environment/Nature/Prefabs";

    [MenuItem("Tools/Dungeon/Wall Crack/Build Assets")]
    public static void BuildAll()
    {
        Directory.CreateDirectory(Root);
        AssetDatabase.Refresh();

        Cubemap cube = BuildOutsideCubemap(Root + "/Outside_Cubemap.asset", 512);
        Texture2D dot = BuildSoftDot(Root + "/T_SoftDot.png");
        Texture2D shaftTex = BuildShaftGradient(Root + "/T_ShaftGradient.png");

        Material rim = MakeMat(Root + "/M_CrackRim.mat", "Universal Render Pipeline/Lit", m =>
        {
            m.SetColor("_BaseColor", new Color(0.16f, 0.14f, 0.13f));
            m.SetFloat("_Smoothness", 0.05f);
        });
        Material outside = MakeMat(Root + "/M_CrackOutside.mat", "DIMAZE/OutsideWindow", m =>
        {
            m.SetTexture("_Cube", cube);
            m.SetFloat("_Exposure", 1.15f);
            m.SetFloat("_EdgeHaze", 0.12f);
            m.SetColor("_Tint", Color.white);
            m.SetColor("_HazeColor", new Color(0.10f, 0.08f, 0.14f));
            m.SetFloat("_Procedural", 1f);   // 2026-10-05: 外の景色は計算で描く（方角・高さで変わる）
            m.SetFloat("_SunAzimuth", 110f);
            m.SetFloat("_SunElevation", 4f);
            m.SetFloat("_CloudSpeed", 0.015f);
        });
        Material shaft = MakeMat(Root + "/M_CrackShaft.mat", "DIMAZE/LightShaft", m =>
        {
            m.SetTexture("_MainTex", shaftTex);
            m.SetColor("_Tint", ShaftTint);
            m.SetFloat("_Intensity", 0.30f);
            m.SetFloat("_NearFade", 3f);
        });
        Material dust = MakeMat(Root + "/M_CrackDust.mat", "DIMAZE/LightShaft", m =>
        {
            m.SetTexture("_MainTex", dot);
            m.SetColor("_Tint", ShaftTint);
            m.SetFloat("_Intensity", 1.0f);
            m.SetFloat("_NearFade", 0.8f);
        });

        var shapes = new (string name, float w, float h, float jag, int seed)[]
        {
            ("Slit", 0.55f, 2.1f, 0.22f, 11),
            ("Hole", 1.35f, 1.15f, 0.30f, 23),
            ("Gash", 0.9f, 1.7f, 0.28f, 37),
        };

        foreach (var s in shapes)
        {
            List<Vector2> inner = JaggedOutline(s.w, s.h, s.jag, s.seed, 22);
            Mesh window = BuildWindowMesh(inner);
            Mesh rimMesh = BuildRimMesh(inner, s.seed + 1);
            Mesh shaftMesh = BuildShaftMesh(s.w, s.h);
            window = SaveMesh(window, $"{Root}/Crack_{s.name}_Window.asset");
            rimMesh = SaveMesh(rimMesh, $"{Root}/Crack_{s.name}_Rim.asset");
            shaftMesh = SaveMesh(shaftMesh, $"{Root}/Crack_{s.name}_Shaft.asset");
            BuildPrefab($"{Root}/P_WallCrack_{s.name}.prefab", s.w, s.h, window, rimMesh, shaftMesh, outside, rim, shaft, dust);
        }

        AssetDatabase.SaveAssets();
        Debug.Log("[WallCrackBuilder] 壁の裂け目の素材を作りました: " + Root);
    }

    // ------------------------------------------------------------------ 外の景色

    const string TitleArt = "Assets/_Project/RogueAI/Scenes/Title/Art/Backdrop";

    /// <summary>タイトル画面の世界（紫の空・暗い雲・空の門・暗い平原）で外の景色を焼き直し、光の色も合わせる。</summary>
    [MenuItem("Tools/Dungeon/Wall Crack/Rebuild Outside View (Title World)")]
    public static void RebuildOutsideView()
    {
        BuildOutsideCubemap(Root + "/Outside_Cubemap.asset", 512);
        RetintExisting();
        AssetDatabase.SaveAssets();
        Debug.Log("[WallCrackBuilder] 外の景色をタイトルの世界で焼き直しました。");
    }

    // 外から差し込む光の色（タイトルの空の色）
    static readonly Color BeamColor = new Color(1f, 0.82f, 0.62f);
    static readonly Color ShaftTint = new Color(1f, 0.90f, 0.74f, 1f);
    static readonly Color DustColor = new Color(1f, 0.92f, 0.78f, 0.6f);

    static void RetintExisting()
    {
        var shaft = AssetDatabase.LoadAssetAtPath<Material>(Root + "/M_CrackShaft.mat");
        if (shaft != null) { shaft.SetColor("_Tint", ShaftTint); EditorUtility.SetDirty(shaft); }
        var dust = AssetDatabase.LoadAssetAtPath<Material>(Root + "/M_CrackDust.mat");
        if (dust != null) { dust.SetColor("_Tint", ShaftTint); EditorUtility.SetDirty(dust); }

        foreach (string guid in AssetDatabase.FindAssets("P_WallCrack_ t:Prefab", new[] { Root }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            var root = PrefabUtility.LoadPrefabContents(p);
            foreach (var l in root.GetComponentsInChildren<Light>(true)) l.color = BeamColor;
            foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true)) { var m = ps.main; m.startColor = DustColor; }
            PrefabUtility.SaveAsPrefabAsset(root, p);
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// 塔の内側から外を見た景色を 6 方向に焼く。絵はタイトル画面の素材をそのまま使う:
    /// 空のグラデーション（L01）、暗い雲（L06）、はるか下の平原（L09）、真上の空の門（L03/L04/L05）。
    /// カメラは塔の中腹（地面の 90m 上）。塔そのものは自分の背中側なので映さない。
    /// </summary>
    public static Cubemap BuildOutsideCubemap(string path, int size)
    {
        var temp = new List<Object>();
        Vector3 origin = new Vector3(0f, 20000f, 0f);
        var root = new GameObject("__OutsideDiorama");
        root.hideFlags = HideFlags.DontSave;
        root.transform.position = origin;
        temp.Add(root);

        Texture2D T(string n) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{TitleArt}/{n}.png");
        Shader spriteShader = Shader.Find("Sprites/Default");
        Material SpriteMat(Texture2D tex, Color tint)
        {
            var m = new Material(spriteShader) { mainTexture = tex, color = tint };
            temp.Add(m);
            return m;
        }

        Texture2D skyTex = T("L01_BG_SkyGradient");
        Color[] skyCol = SampleColumn(skyTex, 64);
        Color SkyAt(float v) => skyCol[Mathf.Clamp(Mathf.RoundToInt(v * (skyCol.Length - 1)), 0, skyCol.Length - 1)];

        // ---- 空: 円筒（地平線の少し下 → 仰角 45°）＋ 天頂のふた
        const float skyR = 2500f;
        const float vBottom = 0.0f, vHorizon = 0.22f, vTop = 1f;
        var skyMesh = new Mesh { name = "Sky" };
        {
            int seg = 64;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            float yLow = -skyR * 0.25f, yHigh = skyR;
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * skyR;
                v.Add(d + Vector3.up * yLow); uv.Add(new Vector2(0.5f, vBottom));
                v.Add(d + Vector3.up * 0f); uv.Add(new Vector2(0.5f, vHorizon));
                v.Add(d + Vector3.up * yHigh); uv.Add(new Vector2(0.5f, 0.97f));
            }
            int top = v.Count; v.Add(Vector3.up * skyR * 1.6f); uv.Add(new Vector2(0.5f, vTop));
            for (int i = 0; i < seg; i++)
            {
                int a0 = i * 3, b0 = (i + 1) * 3;
                for (int k = 0; k < 2; k++)
                {
                    tri.Add(a0 + k); tri.Add(a0 + k + 1); tri.Add(b0 + k);
                    tri.Add(b0 + k); tri.Add(a0 + k + 1); tri.Add(b0 + k + 1);
                }
                tri.Add(a0 + 2); tri.Add(top); tri.Add(b0 + 2);
            }
            skyMesh.SetVertices(v); skyMesh.SetUVs(0, uv); skyMesh.SetTriangles(tri, 0);
            temp.Add(skyMesh);
        }
        var skyGo = new GameObject("Sky");
        skyGo.transform.SetParent(root.transform, false);
        skyGo.AddComponent<MeshFilter>().sharedMesh = skyMesh;
        var skyMat = SpriteMat(skyTex, Color.white);
        skyMat.SetInt("_Cull", 0);
        var skyR_ = skyGo.AddComponent<MeshRenderer>(); skyR_.sharedMaterial = skyMat; skyR_.sortingOrder = -100;

        // ---- 地面: はるか下の暗い平原（タイトルの地面の模様を敷き詰める）。遠くは地平の色に溶かす
        Color horizon = SkyAt(vHorizon * 0.6f);
        var groundMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        temp.Add(groundMat);
        groundMat.SetTexture("_BaseMap", T("L09_GroundTile"));
        groundMat.SetTextureScale("_BaseMap", new Vector2(110f, 76f));
        groundMat.SetColor("_BaseColor", new Color(1.25f, 1.15f, 1.35f));
        var g = GameObject.CreatePrimitive(PrimitiveType.Plane);
        Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(root.transform, false);
        g.transform.localPosition = new Vector3(0f, -90f, 0f);
        g.transform.localScale = new Vector3(500f, 1f, 500f);
        g.GetComponent<Renderer>().sharedMaterial = groundMat;

        var rng = new System.Random(4242);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        // ---- 雲: タイトルの暗い雲をあちこちに浮かべる（カメラの方を向いた板）
        var cloudMats = new List<Material>();
        for (int i = 0; i <= 6; i++)
        {
            var tex = T("L06_Cloud_near_0" + i);
            if (tex != null) cloudMats.Add(SpriteMat(tex, Color.white));
        }
        if (cloudMats.Count > 0)
        {
            for (int i = 0; i < 70; i++)
            {
                float ang = R(0f, Mathf.PI * 2f);
                float dist = R(500f, 1900f);
                float elev = Mathf.Lerp(-1f, 38f, Mathf.Pow(R(0f, 1f), 1.4f)) * Mathf.Deg2Rad;
                var mat = cloudMats[rng.Next(cloudMats.Count)];
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(root.transform, false);
                Vector3 dir = new Vector3(Mathf.Cos(ang) * Mathf.Cos(elev), Mathf.Sin(elev), Mathf.Sin(ang) * Mathf.Cos(elev));
                q.transform.localPosition = dir * dist;
                q.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                var tex = (Texture2D)mat.mainTexture;
                float wdt = dist * R(0.22f, 0.5f);
                q.transform.localScale = new Vector3(wdt * (rng.Next(2) == 0 ? 1f : -1f), wdt * tex.height / tex.width, 1f);
                var r = q.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                r.sortingOrder = -50 + Mathf.RoundToInt(-dist / 100f); // 近い雲を手前に
            }
        }

        // ---- 空の門: 塔のてっぺんの上、真上に浮かぶ渦と輪（見上げると縁が見える）
        void Gate(string tex, float y, float diameter, int order)
        {
            var t = T(tex);
            if (t == null) return;
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(q.GetComponent<Collider>());
            q.transform.SetParent(root.transform, false);
            q.transform.localPosition = new Vector3(0f, y, 0f);
            q.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // 下を向く
            q.transform.localScale = new Vector3(diameter, diameter, 1f);
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = SpriteMat(t, Color.white);
            r.sortingOrder = order;
        }
        Gate("L03_Gate_CloudRing", 700f, 1900f, 10);
        Gate("L04_Gate_Ring", 690f, 1080f, 11);
        Gate("L05_Gate_Lattice", 685f, 820f, 12);

        // 霧で地面の遠くを地平の色に溶かす（空・雲・門は Sprites/Default なので霧の影響を受けない）
        bool fog = RenderSettings.fog; FogMode fm = RenderSettings.fogMode; float fs = RenderSettings.fogStartDistance, fe = RenderSettings.fogEndDistance; Color fc = RenderSettings.fogColor;
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogStartDistance = 250f; RenderSettings.fogEndDistance = 2300f;
        RenderSettings.fogColor = horizon;

        var camGo = new GameObject("CubeCam");
        camGo.transform.position = origin;
        temp.Add(camGo);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = horizon;
        cam.nearClipPlane = 0.5f;
        cam.farClipPlane = 6000f;
        cam.enabled = false;

        var cube = new Cubemap(size, TextureFormat.RGBA32, false);
        bool ok = cam.RenderToCubemap(cube);

        RenderSettings.fog = fog; RenderSettings.fogMode = fm; RenderSettings.fogStartDistance = fs; RenderSettings.fogEndDistance = fe; RenderSettings.fogColor = fc;
        foreach (var o in temp) if (o != null) Object.DestroyImmediate(o);

        if (!ok)
            Debug.LogWarning("[WallCrackBuilder] RenderToCubemap が失敗しました。");

        var existing = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
        if (existing != null)
        {
            Graphics.CopyTexture(cube, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(cube);
            return existing;
        }
        AssetDatabase.CreateAsset(cube, path);
        return cube;
    }

    /// <summary>読み取り不可のテクスチャでも、中央の縦 1 列の色を下→上で取り出す。</summary>
    static Color[] SampleColumn(Texture2D tex, int count)
    {
        var result = new Color[count];
        if (tex == null) { for (int i = 0; i < count; i++) result[i] = new Color(0.5f, 0.1f, 0.5f); return result; }
        var rt = RenderTexture.GetTemporary(4, count, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(tex, rt);
        var prev = RenderTexture.active; RenderTexture.active = rt;
        var read = new Texture2D(4, count, TextureFormat.RGBA32, false);
        read.ReadPixels(new Rect(0, 0, 4, count), 0, 0); read.Apply();
        RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
        for (int i = 0; i < count; i++) result[i] = read.GetPixel(2, i);
        Object.DestroyImmediate(read);
        return result;
    }

    // ------------------------------------------------------------------ テクスチャ

    static Texture2D BuildSoftDot(string path)
    {
        const int n = 64;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
            float a = Mathf.Clamp01(1f - d); a = a * a;
            t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        return SavePng(t, path);
    }

    static Texture2D BuildShaftGradient(string path)
    {
        // U = 横（中央が濃い）、V = 奥行き（裂け目側が濃い）。ゆるい縞で筋っぽさを出す
        const int w = 128, h = 128;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var rng = new System.Random(7);
        float[] streak = new float[w];
        for (int x = 0; x < w; x++) streak[x] = 0.75f + 0.25f * Mathf.PerlinNoise(x * 0.09f, 3.1f);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float u = x / (w - 1f), v = y / (h - 1f);
            float side = Mathf.Sin(u * Mathf.PI); side = Mathf.Pow(side, 1.6f);
            float len = Mathf.Pow(1f - v, 1.7f);
            float a = side * len * streak[x];
            t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        return SavePng(t, path);
    }

    static Texture2D SavePng(Texture2D t, string path)
    {
        t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.alphaIsTransparency = true;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.mipmapEnabled = true;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ------------------------------------------------------------------ メッシュ

    /// <summary>ギザギザの輪郭（XY 平面、中心原点、反時計回り）。</summary>
    static List<Vector2> JaggedOutline(float w, float h, float jag, int seed, int count)
    {
        var rng = new System.Random(seed);
        var pts = new List<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            float a = i / (float)count * Mathf.PI * 2f;
            float r = 1f + ((float)rng.NextDouble() * 2f - 1f) * jag;
            // 菱形寄りの楕円（割れ目っぽく上下が尖る）
            float cx = Mathf.Cos(a), sy = Mathf.Sin(a);
            float pinch = Mathf.Lerp(1f, 0.55f, Mathf.Abs(sy));
            pts.Add(new Vector2(cx * w * 0.5f * r * pinch, sy * h * 0.5f * r));
        }
        return pts;
    }

    static Mesh BuildWindowMesh(List<Vector2> outline)
    {
        // 中心から扇状。縁の頂点アルファ 0 → シェーダーが縁を霞ませる
        var v = new List<Vector3> { new Vector3(0f, 0f, 0.012f) };
        var c = new List<Color> { new Color(1, 1, 1, 1) };
        foreach (var p in outline) { v.Add(new Vector3(p.x, p.y, 0.012f)); c.Add(new Color(1, 1, 1, 0)); }
        var tri = new List<int>();
        for (int i = 0; i < outline.Count; i++)
        {
            int a = 1 + i, b = 1 + (i + 1) % outline.Count;
            tri.Add(0); tri.Add(b); tri.Add(a); // +Z 向き
        }
        var m = new Mesh { name = "CrackWindow" };
        m.SetVertices(v); m.SetColors(c); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    static Mesh BuildRimMesh(List<Vector2> inner, int seed)
    {
        // 内側の輪郭 → 外側にギザギザに広げた輪郭。内側は壁から浮かせ、外側は壁に沈める（崩れた縁）
        var rng = new System.Random(seed);
        int n = inner.Count;
        var v = new List<Vector3>(); var tri = new List<int>();
        for (int i = 0; i < n; i++)
        {
            Vector2 p = inner[i];
            Vector2 dir = p.normalized;
            float grow = 0.12f + (float)rng.NextDouble() * 0.28f;
            Vector2 q = p + dir * grow;
            v.Add(new Vector3(p.x, p.y, 0.09f));
            v.Add(new Vector3(q.x, q.y, 0.005f));
        }
        for (int i = 0; i < n; i++)
        {
            int i0 = i * 2, o0 = i * 2 + 1, i1 = ((i + 1) % n) * 2, o1 = ((i + 1) % n) * 2 + 1;
            tri.Add(i0); tri.Add(o0); tri.Add(i1);
            tri.Add(i1); tri.Add(o0); tri.Add(o1);
        }
        // 内側の側面（窓の面まで落ちる壁の厚み）
        int baseIdx = v.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 p = inner[i];
            v.Add(new Vector3(p.x, p.y, 0.09f));
            v.Add(new Vector3(p.x, p.y, 0.012f));
        }
        for (int i = 0; i < n; i++)
        {
            int a = baseIdx + i * 2, b = baseIdx + i * 2 + 1, c = baseIdx + ((i + 1) % n) * 2, d = baseIdx + ((i + 1) % n) * 2 + 1;
            tri.Add(a); tri.Add(c); tri.Add(b);
            tri.Add(c); tri.Add(d); tri.Add(b);
        }
        var m = new Mesh { name = "CrackRim" };
        m.SetVertices(v); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    static Mesh BuildShaftMesh(float w, float h)
    {
        // 裂け目から部屋の内側・やや下へ伸びる四角錐台。2 枚の交差板＋外周 4 枚で、どの角度からも見える
        Vector3 dir = Quaternion.Euler(28f, 0f, 0f) * Vector3.forward; // 下向きに 28°
        float len = 6.5f, spread = 1.9f;
        Vector3 farC = dir * len;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color>(); var tri = new List<int>();
        void Quad(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1)
        {
            int s = v.Count;
            v.Add(a0); v.Add(a1); v.Add(b1); v.Add(b0);
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
            col.Add(Color.white); col.Add(Color.white); col.Add(new Color(1, 1, 1, 0.25f)); col.Add(new Color(1, 1, 1, 0.25f));
            tri.Add(s); tri.Add(s + 1); tri.Add(s + 2); tri.Add(s); tri.Add(s + 2); tri.Add(s + 3);
        }
        float hw = w * 0.45f, hh = h * 0.45f;
        Vector3 nx = Vector3.right, ny = Quaternion.Euler(28f, 0f, 0f) * Vector3.up;
        // 交差板
        Quad(-nx * hw, nx * hw, farC - nx * hw * spread, farC + nx * hw * spread);
        Quad(-ny * hh, ny * hh, farC - ny * hh * spread, farC + ny * hh * spread);
        Quad(-nx * hw + ny * hh * 0.3f, nx * hw - ny * hh * 0.3f, farC - nx * hw * spread + ny * hh * 0.4f, farC + nx * hw * spread - ny * hh * 0.4f);
        var m = new Mesh { name = "CrackShaft" };
        m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(tri, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    /// <summary>メッシュをアセットとして保存し、プレハブが参照すべき（保存済みの）メッシュを返す。</summary>
    static Mesh SaveMesh(Mesh m, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            existing.Clear();
            EditorUtility.CopySerialized(m, existing);
            Object.DestroyImmediate(m);
            return existing;
        }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material MakeMat(string path, string shader, System.Action<Material> setup)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find(shader));
            AssetDatabase.CreateAsset(m, path);
        }
        else m.shader = Shader.Find(shader);
        setup(m);
        EditorUtility.SetDirty(m);
        return m;
    }

    // ------------------------------------------------------------------ プレハブ

    static void BuildPrefab(string path, float w, float h, Mesh window, Mesh rimMesh, Mesh shaftMesh,
                            Material outside, Material rim, Material shaft, Material dust)
    {
        var go = new GameObject(Path.GetFileNameWithoutExtension(path));

        GameObject Child(string name, Mesh mesh, Material mat, bool shadows)
        {
            var c = new GameObject(name);
            c.transform.SetParent(go.transform, false);
            c.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = c.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = shadows;
            return c;
        }

        var outsideGo = Child("Outside", window, outside, false);
        Child("Rim", rimMesh, rim, true);
        var shaftGo = Child("LightShaft", shaftMesh, shaft, false);

        // 差し込む光
        var lightGo = new GameObject("SunBeam");
        lightGo.transform.SetParent(go.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, 0f, 0.2f);
        lightGo.transform.localRotation = Quaternion.Euler(28f, 0f, 0f);
        var l = lightGo.AddComponent<Light>();
        l.type = LightType.Spot;
        l.color = BeamColor;
        l.intensity = 4f;
        l.range = 11f;
        l.spotAngle = 55f;
        l.innerSpotAngle = 20f;
        l.shadows = LightShadows.None;

        // 光の中を舞うほこり
        var dustGo = new GameObject("Dust");
        dustGo.transform.SetParent(go.transform, false);
        dustGo.transform.localPosition = new Vector3(0f, -0.6f, 2.2f);
        dustGo.transform.localRotation = Quaternion.Euler(28f, 0f, 0f);
        var ps = dustGo.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true; main.playOnAwake = true; main.duration = 8f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5f, 9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.08f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.06f);
        main.startColor = DustColor;
        main.maxParticles = 60;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.prewarm = true;
        var em = ps.emission; em.rateOverTime = 7f;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(w * 1.6f, h * 1.2f, 4.5f);
        var noise = ps.noise; noise.enabled = true; noise.strength = 0.08f; noise.frequency = 0.25f;
        var col = ps.colorOverLifetime; col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
        var pr = dustGo.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = dust;
        pr.renderMode = ParticleSystemRenderMode.Billboard;

        // 隙間風
        var windGo = new GameObject("WindSource");
        windGo.transform.SetParent(go.transform, false);
        windGo.transform.localPosition = new Vector3(0f, 0f, 0.4f);
        var src = windGo.AddComponent<AudioSource>();
        src.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(WindClipPath);
        src.loop = true; src.playOnAwake = false;
        src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = 1.5f; src.maxDistance = 16f;
        src.dopplerLevel = 0f; src.spread = 80f; src.priority = 150; src.volume = 0f;
        var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        if (mixer != null)
        {
            foreach (var grp in mixer.FindMatchingGroups("BGM"))
                if (grp.name == "BGM") src.outputAudioMixerGroup = grp;
        }

        var wo = go.AddComponent<WindOpening>();
        var so = new SerializedObject(wo);
        so.FindProperty("windSource").objectReferenceValue = src;
        so.FindProperty("innerRadius").floatValue = 4f;
        so.FindProperty("outerRadius").floatValue = 16f;
        so.FindProperty("windVolume").floatValue = 0.55f;
        so.ApplyModifiedPropertiesWithoutUndo();

        // 2026-10-05: 方角・高さで外の景色と差し込む光を変える（実行時には足さない）
        var view = go.AddComponent<WallCrackOutsideView>();
        var vso = new SerializedObject(view);
        vso.FindProperty("outsideRenderer").objectReferenceValue = outsideGo.GetComponent<MeshRenderer>();
        vso.FindProperty("shaftRenderer").objectReferenceValue = shaftGo.GetComponent<MeshRenderer>();
        vso.FindProperty("dustRenderer").objectReferenceValue = pr;
        vso.FindProperty("sunBeam").objectReferenceValue = l;
        vso.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(go, path);
        Object.DestroyImmediate(go);
    }
}
#endif
