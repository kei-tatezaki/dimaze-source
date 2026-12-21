#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// 素材箱の見た目（ぼろい木箱）を作る（2026-11-17。本人「これだと素材箱ってわからなくない？違うモデルが必要。ぼろい木箱とかね」）。
/// DIMAZE > Items > Build Material Crate で <c>Items/Prefabs/P_MaterialCrate.prefab</c> を作り直し、宝箱のプレハブに渡す。
/// 箱は板（立方体）を並べて組む。ふたは後ろの辺の "LidHinge" で回る（<see cref="WorldTreasureChest"/> が開ける）。
/// 形を変える時は、ここを直してメニューから作り直す。
/// </summary>
public static class MaterialCrateBuilder
{
    const string PrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/P_MaterialCrate.prefab";
    const string MatDir = "Assets/_Project/RogueAI/Items/Materials/";
    const string TexDir = "Assets/_Project/RogueAI/Items/Textures/";
    const string ChestPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/P_GrassTreasureChest.prefab";

    static Material Mat(string name, string tex, Color color)
    {
        string path = MatDir + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
        if (tex != null) m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + tex));
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", 0.05f); m.SetFloat("_Metallic", 0f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Transform Plank(Transform parent, string name, Vector3 pos, Vector3 euler, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos; go.transform.localRotation = Quaternion.Euler(euler); go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go.transform;
    }

    [MenuItem("DIMAZE/Items/Build Material Crate")]
    public static void Build()
    {
        // 古びた木: 拠点の箱と同じ板の絵を、灰色がかった暗い色で使う
        var wood = new[]
        {
            Mat("M_CrateOld1", "StorageBox_Plank1.png", new Color(0.62f, 0.56f, 0.50f)),
            Mat("M_CrateOld2", "StorageBox_Plank2.png", new Color(0.50f, 0.45f, 0.40f)),
            Mat("M_CrateOld3", "StorageBox_Plank3.png", new Color(0.70f, 0.62f, 0.52f)),
        };
        Material frame = Mat("M_CrateOldFrame", "StorageBox_Plank2.png", new Color(0.36f, 0.31f, 0.27f));
        Material dark = Mat("M_CrateOldInside", null, new Color(0.07f, 0.05f, 0.04f));
        Material nail = Mat("M_CrateOldNail", null, new Color(0.22f, 0.21f, 0.20f));
        AssetDatabase.SaveAssets();

        const float W = 1.15f, D = 0.8f, H = 0.62f, T = 0.04f;
        var rng = new System.Random(1117);
        System.Func<float, float> J = a => ((float)rng.NextDouble() * 2f - 1f) * a;   // ±a のゆらぎ
        int seq = 0;

        var root = new GameObject("P_MaterialCrate");
        var body = new GameObject("Body").transform; body.SetParent(root.transform, false);

        // 壁: 横板 3 枚ずつ。すき間を空けて、少しずつ曲げる
        const int rows = 3; const float gap = 0.022f; float ph = (H - gap * (rows - 1)) / rows;
        for (int r = 0; r < rows; r++)
        {
            float y = ph * 0.5f + r * (ph + gap);
            // 前: 真ん中の板は割れて、左右の切れ端だけ残っている（中の暗がりが見える）
            if (r == 1)
            {
                Plank(body, "FrontStubL", new Vector3(-W * 0.5f + 0.24f, y - 0.01f, D * 0.5f - T * 0.5f), new Vector3(0f, 0f, -5f), new Vector3(0.42f, ph, T), wood[seq++ % 3]);
                Plank(body, "FrontStubR", new Vector3(W * 0.5f - 0.17f, y + 0.012f, D * 0.5f - T * 0.5f), new Vector3(0f, 0f, 7f), new Vector3(0.28f, ph * 0.9f, T), wood[seq++ % 3]);
            }
            else
                Plank(body, "Front", new Vector3(J(0.01f), y, D * 0.5f - T * 0.5f), new Vector3(0f, 0f, J(1.4f)), new Vector3(W - 0.08f, ph, T), wood[seq++ % 3]);
            Plank(body, "Back", new Vector3(J(0.01f), y, -D * 0.5f + T * 0.5f), new Vector3(0f, 0f, J(1.4f)), new Vector3(W - 0.08f, ph, T), wood[seq++ % 3]);
            Plank(body, "Left", new Vector3(-W * 0.5f + T * 0.5f, y, J(0.01f)), new Vector3(J(1.4f), 90f, 0f), new Vector3(D - 0.08f, ph, T), wood[seq++ % 3]);
            // 右: いちばん上の板は片側の釘が抜けて、ずり落ちている
            if (r == rows - 1)
                Plank(body, "RightSlipped", new Vector3(W * 0.5f - T * 0.5f + 0.01f, y - 0.06f, 0.02f), new Vector3(-9f, 90f, 0f), new Vector3(D - 0.1f, ph, T), wood[seq++ % 3]);
            else
                Plank(body, "Right", new Vector3(W * 0.5f - T * 0.5f, y, J(0.01f)), new Vector3(J(1.4f), 90f, 0f), new Vector3(D - 0.08f, ph, T), wood[seq++ % 3]);
        }
        // 角の柱（高さがそろっていない）
        const float post = 0.085f;
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
            {
                float h = H + J(0.03f);
                Plank(body, "Post", new Vector3(sx * (W * 0.5f - post * 0.5f + 0.012f), h * 0.5f, sz * (D * 0.5f - post * 0.5f + 0.012f)), new Vector3(0f, J(3f), 0f), new Vector3(post, h, post), frame);
            }
        // 前に斜めに打ち付けた当て板（割れた所をふさごうとした跡）と釘
        Plank(body, "Patch", new Vector3(-0.1f, H * 0.5f, D * 0.5f + T * 0.5f), new Vector3(0f, 0f, 33f), new Vector3(0.78f, 0.1f, T * 0.8f), frame);
        Plank(body, "NailA", new Vector3(-0.38f, H * 0.5f - 0.18f, D * 0.5f + T), Vector3.zero, new Vector3(0.03f, 0.03f, 0.02f), nail);
        Plank(body, "NailB", new Vector3(0.18f, H * 0.5f + 0.18f, D * 0.5f + T), Vector3.zero, new Vector3(0.03f, 0.03f, 0.02f), nail);
        // 左の面のすじかい
        Plank(body, "Brace", new Vector3(-W * 0.5f - T * 0.3f, H * 0.5f, 0f), new Vector3(38f, 90f, 0f), new Vector3(D * 0.95f, 0.08f, T * 0.7f), frame);
        // 底と、中の暗がり（割れ目やすき間から見える）
        Plank(body, "Bottom", new Vector3(0f, T * 0.5f, 0f), Vector3.zero, new Vector3(W - 0.04f, T, D - 0.04f), wood[1]);
        Plank(body, "Inside", new Vector3(0f, (H - 0.14f) * 0.5f + T, 0f), Vector3.zero, new Vector3(W - T * 2f - 0.02f, H - 0.14f, D - T * 2f - 0.02f), dark);

        // ふた: 後ろの辺で回る。前後に走る板 4 枚＋桟 2 本。1 枚は角が欠けて短く、1 枚は浮いている
        var hinge = new GameObject("LidHinge").transform; hinge.SetParent(root.transform, false);
        hinge.localPosition = new Vector3(0f, H + 0.005f, -D * 0.5f);
        const int lidPlanks = 4; float lw = (W + 0.04f) / lidPlanks;
        for (int i = 0; i < lidPlanks; i++)
        {
            float x = -W * 0.5f - 0.02f + lw * (i + 0.5f);
            float len = D + 0.05f; float z = len * 0.5f - 0.02f; Vector3 e = new Vector3(0f, J(1.5f), 0f); float y = T * 0.5f;
            if (i == 3) { len *= 0.72f; z = len * 0.5f - 0.02f; }            // 角が欠けている
            if (i == 1) { e = new Vector3(-3.5f, 4f, 0f); y += 0.012f; }      // 浮いている
            Plank(hinge, "LidPlank", new Vector3(x, y, z), e, new Vector3(lw - 0.018f, T, len), wood[seq++ % 3]);
        }
        Plank(hinge, "LidBattenBack", new Vector3(0f, T + 0.018f, 0.14f), new Vector3(0f, 1.5f, 0f), new Vector3(W - 0.06f, 0.036f, 0.09f), frame);
        Plank(hinge, "LidBattenFront", new Vector3(-0.12f, T + 0.018f, D - 0.2f), new Vector3(0f, -2.5f, 0f), new Vector3(W - 0.34f, 0.036f, 0.09f), frame);

        // 目印: 箱の上へ白い光の粒がゆっくり昇る（2026-11-17 本人「白いパーティクルでも上に出す？」。壁ぎわで見落とさないように）
        var sparkleMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Combat/VFX/Heal/Materials/M_HealSparkle_Add.mat");
        var sp = new GameObject("Sparkle"); sp.transform.SetParent(root.transform, false);
        sp.transform.localPosition = new Vector3(0f, H + 0.1f, 0f);
        sp.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // 上向き
        var ps = sp.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true; main.playOnAwake = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);   // 小さいと離れた所から見えない（0.1 で試して見えなかった）
        main.startColor = new Color(1f, 1f, 1f, 0.9f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 40;
        var emission = ps.emission; emission.rateOverTime = 7f;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(W * 0.8f, D * 0.8f, 0.05f);
        var col = ps.colorOverLifetime; col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.8f, 0.65f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;
        var size = ps.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.2f)));
        var noise = ps.noise; noise.enabled = true; noise.strength = 0.12f; noise.frequency = 0.6f;
        var psr = sp.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = sparkleMat;
        psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psr.receiveShadows = false;
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);

        // 宝箱のプレハブに渡す
        var crate = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var chestPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ChestPrefabPath);
        var chest = chestPrefab != null ? chestPrefab.GetComponentInChildren<WorldTreasureChest>(true) : null;
        if (chest != null)
        {
            var so = new SerializedObject(chest);
            so.FindProperty("materialCrateVisual").objectReferenceValue = crate;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(chestPrefab);
        }
        else Debug.LogWarning("[MaterialCrate] 宝箱のプレハブが見つからない: " + ChestPrefabPath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[MaterialCrate] 作った: " + PrefabPath);
    }
}
#endif
