using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 層上昇演出（石の塔）のシェーダーを、起動時に一度だけ見えない所で描いておく。
///
/// <para>
/// 初めて使うシェーダーは、描く瞬間に GPU 向けの準備（コンパイル・パイプライン作成）が走る。
/// 演出の頭でそれが起きると上昇が 1〜2 秒止まって見える。8×8 の見えない画像に
/// 部品を 1 枚ずつ描いておけば、本番では準備済みになる。
/// </para>
/// </summary>
public static class LayerAscentShaderPrewarm
{
    const string KitResource = "LayerAscent/LayerAscentKit";
    static bool s_done;

    public static void Run()
    {
        if (s_done)
            return;
        s_done = true;

        var kit = Resources.Load<LayerAscentKit>(KitResource);
        if (kit == null)
            return;

        var materials = new List<Material>
        {
            kit.wallMaterial, kit.bossWallMaterial, kit.pillarMaterial, kit.torchMaterial, kit.ledgeMaterial,
            kit.flameMaterial, kit.windowMaterial, kit.outsideSkyMaterial, kit.groundMaterial, kit.rockMaterial, kit.brazierMaterial,
            Resources.Load<Material>("LayerAscent/M_LayerAscentTower"),
            Resources.Load<Material>("LayerAscent/M_LayerAscentGlow"),
            Resources.Load<Material>("LayerAscent/M_LayerAscentCloud"),
            Resources.Load<Material>("LayerAscent/M_LayerAscentSky"),
        };

        if (kit.wallVariantMaterials != null)
            materials.AddRange(kit.wallVariantMaterials);

        int layer = LayerMask.NameToLayer(DungeonLayerAscentStage3D.LayerName);
        if (layer < 0)
            layer = 0;

        // 現場から遠く離れた所で描く（演出の舞台よりさらに上）。
        var root = new GameObject("LayerAscentShaderPrewarm") { hideFlags = HideFlags.HideAndDontSave };
        root.transform.position = new Vector3(0f, 40000f, 0f);

        Mesh quad = BuildQuad();
        for (int i = 0; i < materials.Count; i++)
        {
            if (materials[i] == null)
                continue;

            var go = new GameObject("Warm_" + materials[i].name) { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = new Vector3((i % 4 - 1.5f) * 0.6f, (i / 4 - 1f) * 0.6f, 3f);
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = materials[i];
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        var camGo = new GameObject("WarmCamera") { hideFlags = HideFlags.HideAndDontSave };
        camGo.transform.SetParent(root.transform, false);
        var cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.cullingMask = 1 << layer;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 20f;
        cam.fieldOfView = 60f;
        cam.allowHDR = true;
        var data = camGo.AddComponent<UniversalAdditionalCameraData>();
        data.renderPostProcessing = false;
        data.SetRenderer(1);

        var rt = new RenderTexture(8, 8, 16, RenderTextureFormat.DefaultHDR);
        cam.targetTexture = rt;
        cam.Render();
        cam.targetTexture = null;

        rt.Release();
        Object.Destroy(rt);
        Object.Destroy(quad);
        Object.Destroy(root);
    }

    static Mesh BuildQuad()
    {
        var m = new Mesh { name = "WarmQuad", hideFlags = HideFlags.HideAndDontSave };
        m.vertices = new[] { new Vector3(-0.25f, -0.25f, 0), new Vector3(0.25f, -0.25f, 0), new Vector3(0.25f, 0.25f, 0), new Vector3(-0.25f, 0.25f, 0) };
        m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        m.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
        m.uv = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
        m.uv2 = new[] { Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero };
        m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        m.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
        return m;
    }
}
