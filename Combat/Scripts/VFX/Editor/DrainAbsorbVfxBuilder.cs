using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 吸収エフェクト（光の粒がこちらへ吸い寄せられる）を生成してプレハブ化する。
/// メニュー: Tools → RogueAI → 吸収エフェクトを生成
///
/// 粒はカメラを向く板ポリ。ここは 3D にしない。
/// 小さく速く動くものは立体にしても形が読めず、頂点が増えるだけになる。
/// （牙は止まって見せるので 3D、粒は流れるので板、と使い分ける）
/// </summary>
public static class DrainAbsorbVfxBuilder
{
    const string VfxRoot = "Assets/_Project/RogueAI/Combat/VFX/DrainAbsorb";
    const string TexFolder = VfxRoot + "/Textures";
    const string MatFolder = VfxRoot + "/Materials";
    const string MeshFolder = VfxRoot + "/Meshes";
    const string PrefabFolder = VfxRoot + "/Prefabs";

    const int MoteCount = 12;
    const float MoteSize = 0.30f;

    [MenuItem("Tools/RogueAI/吸収エフェクトを生成", false, 202)]
    public static void Build()
    {
        EnsureFolder(TexFolder);
        EnsureFolder(MatFolder);
        EnsureFolder(MeshFolder);
        EnsureFolder(PrefabFolder);

        Texture2D moteTex = CreateTexture("T_DrainMote", 128, 128, PaintMote);
        Material moteMat = CreateAdditive("M_DrainMote", moteTex);

        Mesh quad = BuildQuad();
        string meshPath = MeshFolder + "/DrainMoteQuad.asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(quad, meshPath);

        var root = new GameObject("VFX_DrainAbsorb");
        var motes = new List<Renderer>();
        for (int i = 0; i < MoteCount; i++)
        {
            var go = new GameObject("Mote_" + i.ToString("00"));
            go.transform.SetParent(root.transform, false);
            go.transform.localScale = Vector3.one * MoteSize;
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = moteMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            go.AddComponent<FaceCameraBillboard>();
            motes.Add(mr);
        }

        var vfx = root.AddComponent<DrainAbsorbVfx>();
        vfx.Configure(motes.ToArray());

        string prefabPath = PrefabFolder + "/VFX_DrainAbsorb.prefab";
        AssetDatabase.DeleteAsset(prefabPath);
        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Selection.activeObject = saved;
        EditorGUIUtility.PingObject(saved);
        Debug.Log("[DrainAbsorbVfxBuilder] 生成: " + prefabPath + "  粒=" + MoteCount);
    }

    static Mesh BuildQuad()
    {
        var m = new Mesh { name = "DrainMoteQuad" };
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

    /// <summary>光の粒。芯が白く、外に向けてなだらかに消える。</summary>
    static void PaintMote(Texture2D tex)
    {
        int w = tex.width, h = tex.height;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float u = (x / (float)(w - 1) - 0.5f) * 2f;
            float v = (y / (float)(h - 1) - 0.5f) * 2f;
            float d = Mathf.Sqrt(u * u + v * v);
            float a = 1f - Ramp(0f, 1f, Mathf.Clamp01(d));
            a = a * a;                       // 芯を締める
            var c = Color.Lerp(new Color(0.35f, 1f, 0.45f), Color.white, a * a);
            c.a = a;
            tex.SetPixel(x, y, Premultiply(c));
        }
        tex.Apply();
    }

    /// <summary>GLSL の smoothstep（Unity の Mathf.SmoothStep とは別物）。</summary>
    static float Ramp(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-5f, b - a));
        return t * t * (3f - 2f * t);
    }

    static Color Premultiply(Color c)
    {
        c.r *= c.a; c.g *= c.a; c.b *= c.a;
        return c;
    }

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

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        Directory.CreateDirectory(path);
        AssetDatabase.Refresh();
    }
}
