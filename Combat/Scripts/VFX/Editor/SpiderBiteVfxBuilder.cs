using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 「かみつく」エフェクト（上下の牙の列）を手続き的に生成してプレハブ化する。
/// メニュー: Tools → RogueAI → かみつきエフェクトを生成
///
/// <see cref="SurfaceImpactVfxBuilder"/> と同じ方式。何度実行しても同じ場所を上書きする。
///
/// **牙は 3D メッシュ。** 最初は板ポリ＋テクスチャで作ったが、
/// どの角度から見ても平たく、牙に見えなかった。円錐を反らせた実体を持たせて、
/// ライトを拾わせたほうが速いし確実だった。
/// </summary>
public static class SpiderBiteVfxBuilder
{
    const string VfxRoot = "Assets/_Project/RogueAI/Combat/VFX/BiteFangs";
    const string TexFolder = VfxRoot + "/Textures";
    const string MatFolder = VfxRoot + "/Materials";
    const string MeshFolder = VfxRoot + "/Meshes";
    const string PrefabFolder = VfxRoot + "/Prefabs";

    // 口の寸法。蜘蛛の噛みつきが届く 2.85 m に対して、口の幅は少し狭くする
    const int UpperFangCount = 9;
    const int LowerFangCount = 8;
    const float JawWidth = 2.4f;
    const float ArcSagitta = 0.34f;   // 端ほど奥へ。口が丸く見える
    const float HingeBack = 1.05f;    // ヒンジ（回転軸）を口の後ろに置く距離
    // 牙の根元を中心からどれだけ離すか。牙は根元から length ぶん相手側へ伸びるので、
    // これが length より小さいほど上下が食い込む
    const float JawGap = 0.92f;   // 実測: 食い込み = 2×(FangLength − JawGap) ≈ 0.26 m

    // 牙 1 本
    const float FangLength = 1.05f;
    const float FangRadius = 0.105f;
    const int FangRadialSegments = 10;
    const int FangRings = 7;
    const float FangCurve = 0.16f;    // 内側への反り
    const float FangFlatten = 0.72f;  // 断面を平たくする（真円だと角に見える）

    [MenuItem("Tools/RogueAI/かみつきエフェクトを生成", false, 201)]
    public static void Build()
    {
        EnsureFolder(TexFolder);
        EnsureFolder(MatFolder);
        EnsureFolder(MeshFolder);
        EnsureFolder(PrefabFolder);

        Mesh fangMesh = BuildFangMesh();
        string fangMeshPath = MeshFolder + "/BiteFang.asset";
        AssetDatabase.DeleteAsset(fangMeshPath);
        AssetDatabase.CreateAsset(fangMesh, fangMeshPath);

        Mesh quad = BuildQuadMesh();
        string quadPath = MeshFolder + "/BiteGlowQuad.asset";
        AssetDatabase.DeleteAsset(quadPath);
        AssetDatabase.CreateAsset(quad, quadPath);

        Texture2D glowTex = CreateTexture("T_BiteGlow", 128, 128, PaintGlow);
        Material fangMat = CreateFangMaterial("M_BiteFang");
        Material glowMat = CreateAdditive("M_BiteGlow", glowTex);

        var root = new GameObject("VFX_BiteFangs");
        var fangs = new List<Renderer>();

        // 噛み合った所の光
        var glow = new GameObject("CenterGlow");
        glow.transform.SetParent(root.transform, false);
        glow.transform.localScale = new Vector3(JawWidth * 0.8f, JawWidth * 0.55f, 1f);
        Renderer glowRenderer = AddRenderer(glow, quad, glowMat);

        // 顎はヒンジ（口の後ろ）を原点にして、そこから牙を前へ並べる。
        // こうすると localRotation.x を回すだけで噛む動きになる。
        var upper = new GameObject("UpperJaw");
        upper.transform.SetParent(root.transform, false);
        upper.transform.localPosition = new Vector3(0f, 0f, -HingeBack);
        BuildFangRow(upper.transform, fangMesh, fangMat, UpperFangCount, true, fangs);

        var lower = new GameObject("LowerJaw");
        lower.transform.SetParent(root.transform, false);
        lower.transform.localPosition = new Vector3(0f, 0f, -HingeBack);
        BuildFangRow(lower.transform, fangMesh, fangMat, LowerFangCount, false, fangs);

        var vfx = root.AddComponent<BiteFangsVfx>();
        vfx.Configure(upper.transform, lower.transform, fangs.ToArray(), glowRenderer);

        string prefabPath = PrefabFolder + "/VFX_BiteFangs.prefab";
        AssetDatabase.DeleteAsset(prefabPath);
        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Selection.activeObject = saved;
        EditorGUIUtility.PingObject(saved);
        Debug.Log("[SpiderBiteVfxBuilder] 生成: " + prefabPath
                  + "  牙 上" + UpperFangCount + " 下" + LowerFangCount
                  + "  牙メッシュ " + fangMesh.vertexCount + "頂点");
    }

    /// <summary>牙を弧に沿って並べる。上顎は下向き、下顎は上向き。</summary>
    static void BuildFangRow(
        Transform jaw, Mesh mesh, Material mat, int count, bool isUpper, List<Renderer> outFangs)
    {
        float sign = isUpper ? 1f : -1f;
        for (int i = 0; i < count; i++)
        {
            float u = count > 1 ? i / (float)(count - 1) : 0.5f;
            float x = Mathf.Lerp(-JawWidth * 0.5f, JawWidth * 0.5f, u);
            float centered = (u - 0.5f) * 2f;                  // -1..1
            float z = HingeBack - ArcSagitta * (centered * centered);

            // 端の牙は短く。真ん中が一番長い口の形にする
            float lengthScale = Mathf.Lerp(1f, 0.60f, Mathf.Abs(centered));

            var go = new GameObject((isUpper ? "Fang_U_" : "Fang_L_") + i.ToString("00"));
            go.transform.SetParent(jaw, false);
            go.transform.localPosition = new Vector3(x, sign * JawGap, z);

            // 牙は +Y に伸びるメッシュ。上顎は 180 度倒して牙先を下に向ける。
            // さらに端の牙ほど内側へ倒して、口が窄まって見えるようにする
            float inward = -centered * 12f;
            go.transform.localRotation = isUpper
                ? Quaternion.Euler(0f, 0f, 180f + inward)
                : Quaternion.Euler(0f, 0f, inward);
            go.transform.localScale = new Vector3(1f, lengthScale, 1f);

            outFangs.Add(AddRenderer(go, mesh, mat));
        }
    }

    static Renderer AddRenderer(GameObject go, Mesh mesh, Material mat)
    {
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        return mr;
    }

    // ---------------------------------------------------------------- メッシュ
    /// <summary>
    /// 牙。原点が根元で +Y へ伸びる。
    /// 先へ行くほど細り、内側（-Z）へ反る。断面は少し平たい楕円。
    /// </summary>
    static Mesh BuildFangMesh()
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int ring = 0; ring <= FangRings; ring++)
        {
            float t = ring / (float)FangRings;              // 0=根元 1=先端
            float radius = FangRadius * Mathf.Pow(1f - t, 0.72f);
            float y = FangLength * t;
            float bendZ = -FangCurve * t * t;               // 先ほど内側へ反る

            for (int s = 0; s < FangRadialSegments; s++)
            {
                float a = s / (float)FangRadialSegments * Mathf.PI * 2f;
                float cx = Mathf.Cos(a) * radius;
                float cz = Mathf.Sin(a) * radius * FangFlatten;
                verts.Add(new Vector3(cx, y, cz + bendZ));
                norms.Add(new Vector3(cx, radius * 0.35f, cz).normalized);
                uvs.Add(new Vector2(s / (float)FangRadialSegments, t));
            }
        }

        for (int ring = 0; ring < FangRings; ring++)
        {
            int a0 = ring * FangRadialSegments;
            int b0 = (ring + 1) * FangRadialSegments;
            for (int s = 0; s < FangRadialSegments; s++)
            {
                int s1 = (s + 1) % FangRadialSegments;
                tris.Add(a0 + s); tris.Add(b0 + s); tris.Add(a0 + s1);
                tris.Add(a0 + s1); tris.Add(b0 + s); tris.Add(b0 + s1);
            }
        }

        // 根元の蓋。開けたままだと中が見えて筒に見える
        int capCenter = verts.Count;
        verts.Add(new Vector3(0f, 0f, 0f));
        norms.Add(Vector3.down);
        uvs.Add(new Vector2(0.5f, 0f));
        for (int s = 0; s < FangRadialSegments; s++)
        {
            int s1 = (s + 1) % FangRadialSegments;
            tris.Add(capCenter); tris.Add(s); tris.Add(s1);
        }

        var m = new Mesh { name = "BiteFang" };
        m.SetVertices(verts);
        m.SetNormals(norms);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static Mesh BuildQuadMesh()
    {
        var m = new Mesh { name = "BiteGlowQuad" };
        m.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
            new Vector3( 0.5f,  0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
        };
        m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // ---------------------------------------------------------------- 材質
    /// <summary>牙。象牙色の実体＋発光。半透明にして消えられるようにする。</summary>
    static Material CreateFangMaterial(string name)
    {
        string path = MatFolder + "/" + name + ".mat";
        AssetDatabase.DeleteAsset(path);

        var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", new Color(0.98f, 0.94f, 0.86f, 1f));
        m.SetFloat("_Smoothness", 0.62f);
        m.SetFloat("_Metallic", 0f);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", new Color(1f, 0.46f, 0.14f) * 3f);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

        // 消えられるように Transparent
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);   // Alpha
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material CreateAdditive(string name, Texture2D tex)
    {
        string path = MatFolder + "/" + name + ".mat";
        AssetDatabase.DeleteAsset(path);

        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                    ?? Shader.Find("Particles/Standard Unlit");
        var m = new Material(sh);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);

        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 1f);   // Additive
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");

        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // ---------------------------------------------------------------- 絵
    /// <summary>
    /// GLSL の smoothstep（a→b で 0→1 のランプ）。
    /// **Unity の <see cref="Mathf.SmoothStep"/> は別物**で a と b の *間の値* を返す。
    /// 最初それで書いてアルファが全域 0.22 に潰れた。
    /// </summary>
    static float Ramp(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-5f, b - a));
        return t * t * (3f - 2f * t);
    }

    /// <summary>加算合成なので RGB をアルファで前乗算しておく。</summary>
    static Color Premultiply(Color c)
    {
        c.r *= c.a; c.g *= c.a; c.b *= c.a;
        return c;
    }

    static void PaintGlow(Texture2D tex)
    {
        int w = tex.width, h = tex.height;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float u = (x / (float)(w - 1) - 0.5f) * 2f;
            float v = (y / (float)(h - 1) - 0.5f) * 2f;
            float d = Mathf.Sqrt(u * u * 0.55f + v * v);
            float a = 1f - Ramp(0f, 1f, Mathf.Clamp01(d));
            Color c = Color.Lerp(new Color(1f, 0.42f, 0.10f), new Color(1f, 0.93f, 0.75f), a * a);
            c.a = a * a * 0.7f;
            tex.SetPixel(x, y, Premultiply(c));
        }
        tex.Apply();
    }

    // ---------------------------------------------------------------- 道具
    static Texture2D CreateTexture(string name, int w, int h, System.Action<Texture2D> paint)
    {
        string path = TexFolder + "/" + name + ".png";
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        paint(tex);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path);

        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = TextureImporterType.Default;
        imp.alphaIsTransparency = true;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.mipmapEnabled = false;
        imp.textureCompression = TextureImporterCompression.Uncompressed;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        Directory.CreateDirectory(path);
        AssetDatabase.Refresh();
    }
}
