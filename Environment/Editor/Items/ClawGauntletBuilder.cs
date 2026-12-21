#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 竜爪ナックル（籠手と一体の竜の爪）をコードで組み立てる。
/// DIMAZE > Items > Build Claw Gauntlet で、メッシュ・マテリアル・装備プレハブ・落ちている見た目・アイコンまで作り直す。
///
/// ■ 見た目（2026-09-22 自分）
///   ・籠手と一体の竜の爪。性能はナックルのまま（見た目と演出だけ）
///   ・爪はつららと同じ作り（面の立った結晶＋強い発光）。籠手本体はキャラと同じセル調で塗り、爪との差で見せる
///   ・振りに残る爪の光の筋、当たった所の引っかき傷（ClawGauntletFx）
///
/// ■ メッシュの座標（ローカル。手に付けるとき 0.4 倍）
///   +X = 殴る向き（拳の前）、Y = 指の並び（+Y が人差し指側）、-Z = 手の甲、+Z = 手のひら
///   握った拳はおよそ x -0.13〜0.11 / y -0.09〜0.09 / z -0.10〜0.10 に収まる（hero_punchA の伸び切りで実測）
///   原点 = 手のひらの中。装備プレハブの WeaponGrip は旧ナックルと同じ位置・向きのまま
/// </summary>
public static class ClawGauntletBuilder
{
    public const string ArtFolder = "Assets/_Project/RogueAI/Items/Art/ClawGauntlet";
    public const string MeshPath = ArtFolder + "/ClawGauntlet.mesh";
    public const string PlateMatPath = ArtFolder + "/ClawGauntlet_Plate.mat";
    public const string TrimMatPath = ArtFolder + "/ClawGauntlet_Trim.mat";
    public const string ClawMatPath = ArtFolder + "/ClawGauntlet_Claw.mat";

    const string EquipPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/Equippables/Knuckle.prefab";
    const string DropPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_Knuckle.prefab";
    const string IconPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_Knuckle.prefab";
    const string ItemDataPath = "Assets/_Project/RogueAI/Items/Data/Item_Knuckle.asset";
    const string TrailMatPath = "Assets/_Project/RogueAI/Characters/Player/texture/DodgeTrail.mat";
    // 音（sfx_source から。元ファイルは同じフォルダの SOURCES.txt）
    const string SfxDir = "Assets/_Project/RogueAI/Audio/Weapons/Claw/";
    static readonly string[] SwingSfx = { "SFX_Claw_Swing_01", "SFX_Claw_Swing_02", "SFX_Claw_Swing_03", "SFX_Claw_Swing_04" };

    // 爪（4 本）。根元は拳の甲側・拳頭の上。前へ出てから手のひら側へ曲がる（鉤爪）
    static readonly float[] ClawRowY = { 0.084f, 0.028f, -0.028f, -0.084f };
    static readonly float[] ClawLength = { 0.95f, 1.08f, 1.04f, 0.86f };
    const float ClawRootX = 0.085f;
    const float ClawRootZ = -0.1f;
    const float ClawReach = 0.44f;     // 前への伸び
    const float ClawCurl = 0.3f;      // 手のひら側への曲がり
    const float ClawHalfWidth = 0.036f;
    const float ClawHalfHeight = 0.062f;
    const int ClawSegments = 10;

    public static int ClawCount => ClawRowY.Length;

    [MenuItem("DIMAZE/Items/Build Claw Gauntlet")]
    public static void BuildAll()
    {
        Mesh mesh = BuildMesh(out Vector3[] tips);
        BuildMaterials();
        BuildEquipPrefab(mesh, tips);
        BuildDropVisual(mesh);
        BuildIconPrefab(mesh);
        UpdateItemData();
        AssetDatabase.SaveAssets();
        // 発光のキーワードは保存時の整え直しで落ちることがあるので、最後にもう一度立てる
        Material clawMat = AssetDatabase.LoadAssetAtPath<Material>(ClawMatPath);
        if (clawMat != null && !clawMat.IsKeywordEnabled("_EMISSION"))
        {
            clawMat.EnableKeyword("_EMISSION");
            EditorUtility.SetDirty(clawMat);
            AssetDatabase.SaveAssets();
        }
        Debug.Log("[ClawGauntletBuilder] 竜爪ナックルを作り直しました。");
    }

    // ================================================================== メッシュ

    class Parts
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector3> n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<int>[] tris = { new List<int>(), new List<int>(), new List<int>() };

        /// <summary>面ごとに頂点を分けた三角形（面が立って見える）。表は outward 側に向ける。</summary>
        public void Tri(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
        {
            Vector3 nrm = Vector3.Cross(b - a, c - a);
            if (nrm.sqrMagnitude < 1e-12f)
                return;
            if (Vector3.Dot(nrm, outward) < 0f)
            {
                Vector3 t = b; b = c; c = t;
                nrm = -nrm;
            }
            nrm.Normalize();
            int s = v.Count;
            v.Add(a); v.Add(b); v.Add(c);
            n.Add(nrm); n.Add(nrm); n.Add(nrm);
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(0, 1));
            tris[sub].Add(s); tris[sub].Add(s + 1); tris[sub].Add(s + 2);
        }

        public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            Tri(sub, a, b, c, outward);
            Tri(sub, a, c, d, outward);
        }
    }

    const int SubPlate = 0, SubTrim = 1, SubClaw = 2;

    public static Mesh BuildMesh(out Vector3[] clawTips)
    {
        EnsureFolder(ArtFolder);
        var p = new Parts();

        // 1) 手の甲の板（前後 2 枚。前の板を少し高くして重ねる）
        AddPrism(p, SubPlate, new Vector3(-0.135f, 0f, -0.112f), new Vector3(-0.02f, 0f, -0.112f),
            Vector3.up, Vector3.forward, Octagon(0.092f, 0.016f, 0.01f), 1.0f, 0.96f);
        AddPrism(p, SubPlate, new Vector3(-0.035f, 0f, -0.12f), new Vector3(0.07f, 0f, -0.118f),
            Vector3.up, Vector3.forward, Octagon(0.098f, 0.017f, 0.01f), 1.0f, 0.97f);

        // 2) 拳頭の上の横木（金）。爪の根元をまとめる
        AddPrism(p, SubTrim, new Vector3(0.088f, -0.105f, -0.105f), new Vector3(0.088f, 0.105f, -0.105f),
            Vector3.right, Vector3.forward, Octagon(0.03f, 0.022f, 0.01f), 1f, 1f);

        // 3) 手首の輪（本体）と縁（金）。腕の向き（+X）の筒
        AddTube(p, SubPlate, new Vector3(-0.2f, 0f, 0f), new Vector3(-0.13f, 0f, 0f), 0.118f, 0.108f, 0.014f, 16);
        AddTube(p, SubTrim, new Vector3(-0.215f, 0f, 0f), new Vector3(-0.195f, 0f, 0f), 0.126f, 0.124f, 0.012f, 16);

        // 4) 爪（光る結晶）
        clawTips = new Vector3[ClawRowY.Length];
        for (int i = 0; i < ClawRowY.Length; i++)
            clawTips[i] = AddClaw(p, ClawRowY[i], ClawLength[i]);

        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        bool isNew = mesh == null;
        if (isNew)
            mesh = new Mesh();
        mesh.Clear();
        mesh.name = "ClawGauntlet";
        mesh.SetVertices(p.v);
        mesh.SetNormals(p.n);
        mesh.SetUVs(0, p.uv);
        mesh.subMeshCount = 3;
        for (int s = 0; s < 3; s++)
            mesh.SetTriangles(p.tris[s], s);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        if (isNew)
            AssetDatabase.CreateAsset(mesh, MeshPath);
        else
            EditorUtility.SetDirty(mesh);
        return mesh;
    }

    /// <summary>角を落とした長方形（八角形）。u 方向の半幅 halfU、v 方向の半幅 halfV。</summary>
    static Vector2[] Octagon(float halfU, float halfV, float chamfer)
    {
        float c = Mathf.Min(chamfer, Mathf.Min(halfU, halfV) * 0.9f);
        return new[]
        {
            new Vector2(halfU - c, halfV), new Vector2(halfU, halfV - c),
            new Vector2(halfU, -halfV + c), new Vector2(halfU - c, -halfV),
            new Vector2(-halfU + c, -halfV), new Vector2(-halfU, -halfV + c),
            new Vector2(-halfU, halfV - c), new Vector2(-halfU + c, halfV),
        };
    }

    /// <summary>断面 profile を start→end に押し出す。端の太さは startScale / endScale。両端にふた。</summary>
    static void AddPrism(Parts p, int sub, Vector3 start, Vector3 end, Vector3 u, Vector3 v, Vector2[] profile,
        float startScale, float endScale)
    {
        int n = profile.Length;
        var a = new Vector3[n];
        var b = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            a[i] = start + (u * profile[i].x + v * profile[i].y) * startScale;
            b[i] = end + (u * profile[i].x + v * profile[i].y) * endScale;
        }
        Vector3 axis = (end - start).normalized;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Vector3 mid = (a[i] + a[j] + b[i] + b[j]) * 0.25f;
            Vector3 center = Vector3.Lerp(start, end, 0.5f);
            Vector3 outward = Vector3.ProjectOnPlane(mid - center, axis);
            p.Quad(sub, a[i], a[j], b[j], b[i], outward);
        }
        for (int i = 1; i < n - 1; i++)
        {
            p.Tri(sub, a[0], a[i], a[i + 1], -axis);
            p.Tri(sub, b[0], b[i], b[i + 1], axis);
        }
    }

    /// <summary>+X 向きの筒（厚みあり）。半径は始点 r0・終点 r1。</summary>
    static void AddTube(Parts p, int sub, Vector3 start, Vector3 end, float r0, float r1, float thick, int seg)
    {
        Vector3 axis = (end - start).normalized;
        Vector3 u = Vector3.up, w = Vector3.forward;
        for (int i = 0; i < seg; i++)
        {
            float t0 = i / (float)seg * Mathf.PI * 2f, t1 = (i + 1) / (float)seg * Mathf.PI * 2f;
            Vector3 d0 = u * Mathf.Cos(t0) + w * Mathf.Sin(t0);
            Vector3 d1 = u * Mathf.Cos(t1) + w * Mathf.Sin(t1);
            Vector3 dm = (d0 + d1).normalized;

            Vector3 oa0 = start + d0 * r0, oa1 = start + d1 * r0, ob0 = end + d0 * r1, ob1 = end + d1 * r1;
            Vector3 ia0 = start + d0 * (r0 - thick), ia1 = start + d1 * (r0 - thick);
            Vector3 ib0 = end + d0 * (r1 - thick), ib1 = end + d1 * (r1 - thick);

            p.Quad(sub, oa0, oa1, ob1, ob0, dm);          // 外
            p.Quad(sub, ia0, ia1, ib1, ib0, -dm);         // 内
            p.Quad(sub, oa0, oa1, ia1, ia0, -axis);       // 始点側の縁
            p.Quad(sub, ob0, ob1, ib1, ib0, axis);        // 終点側の縁
        }
    }

    /// <summary>鉤爪 1 本。断面はひし形（上下が刃）。先へ向かって細くなる。先端の位置を返す。</summary>
    static Vector3 AddClaw(Parts p, float rowY, float lengthScale)
    {
        float spread = 1.5f; // 先ほど外へ開く（扇形）
        Vector3 p0 = new Vector3(ClawRootX, rowY, ClawRootZ);
        Vector3 p1 = new Vector3(ClawRootX + ClawReach * 0.45f * lengthScale, rowY * 1.06f, ClawRootZ - 0.02f);
        Vector3 p2 = new Vector3(ClawRootX + ClawReach * 0.9f * lengthScale, rowY * spread, ClawRootZ + ClawCurl * 0.35f * lengthScale);
        Vector3 p3 = new Vector3(ClawRootX + ClawReach * lengthScale, rowY * spread * 1.03f, ClawRootZ + ClawCurl * lengthScale);

        var ring = new Vector3[ClawSegments + 1][];
        var centers = new Vector3[ClawSegments + 1];
        for (int s = 0; s <= ClawSegments; s++)
        {
            float t = s / (float)ClawSegments;
            Vector3 c = Bezier(p0, p1, p2, p3, t);
            Vector3 tan = BezierTangent(p0, p1, p2, p3, t).normalized;
            Vector3 side = Vector3.ProjectOnPlane(Vector3.up, tan).normalized;   // 指の並びの向き
            Vector3 up = Vector3.Cross(tan, side).normalized;                    // 刃の向き（甲⇔手のひら）
            // 根元は太く、先へ向かって細く。先端は点
            float taper = Mathf.Pow(1f - t, 0.85f);
            float hw = ClawHalfWidth * taper * lengthScale;
            float hh = ClawHalfHeight * taper * lengthScale;
            centers[s] = c;
            ring[s] = new[] { c + side * hw, c + up * hh, c - side * hw, c - up * hh * 0.7f };
        }

        for (int s = 0; s < ClawSegments; s++)
        {
            Vector3 mid = (centers[s] + centers[s + 1]) * 0.5f;
            for (int k = 0; k < 4; k++)
            {
                int k1 = (k + 1) % 4;
                Vector3 faceMid = (ring[s][k] + ring[s][k1] + ring[s + 1][k] + ring[s + 1][k1]) * 0.25f;
                p.Quad(SubClaw, ring[s][k], ring[s][k1], ring[s + 1][k1], ring[s + 1][k], faceMid - mid);
            }
        }
        // 根元のふた
        Vector3 rootAxis = -(p1 - p0).normalized;
        p.Tri(SubClaw, ring[0][0], ring[0][1], ring[0][2], rootAxis);
        p.Tri(SubClaw, ring[0][0], ring[0][2], ring[0][3], rootAxis);
        return p3;
    }

    static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float u = 1f - t;
        return u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * c + t * t * t * d;
    }

    static Vector3 BezierTangent(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float u = 1f - t;
        return 3f * u * u * (b - a) + 6f * u * t * (c - b) + 3f * t * t * (d - c);
    }

    // ================================================================== マテリアル

    public static void BuildMaterials()
    {
        EnsureFolder(ArtFolder);
        // 本体と金具はキャラと同じセル調（プレイヤーと同じく地色の持ち上げなし）
        Material plate = EnsureMat(PlateMatPath, "DIMAZE/Character");
        plate.SetColor("_BaseColor", new Color(0.25f, 0.26f, 0.33f));
        SetIf(plate, "_AlbedoGamma", 1f);
        SetIf(plate, "_AlbedoFloor", 0f);
        EditorUtility.SetDirty(plate);

        Material trim = EnsureMat(TrimMatPath, "DIMAZE/Character");
        trim.SetColor("_BaseColor", new Color(0.78f, 0.58f, 0.3f));
        SetIf(trim, "_AlbedoGamma", 1f);
        SetIf(trim, "_AlbedoFloor", 0f);
        EditorUtility.SetDirty(trim);

        // 爪はつららと同じ作り: URP/Lit・つるつる・強い発光（色はレア度で上書きされる）
        Material claw = EnsureMat(ClawMatPath, "Universal Render Pipeline/Lit");
        claw.SetColor("_BaseColor", new Color(0.62f, 0.86f, 1f));
        claw.SetFloat("_Smoothness", 0.95f);
        claw.SetFloat("_Metallic", 0.1f);
        claw.EnableKeyword("_EMISSION");
        claw.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        claw.SetColor("_EmissionColor", new Color(0.45f, 0.8f, 1f) * 2.4f);
        EditorUtility.SetDirty(claw);
    }

    public static Material[] LoadMaterials() => new[]
    {
        AssetDatabase.LoadAssetAtPath<Material>(PlateMatPath),
        AssetDatabase.LoadAssetAtPath<Material>(TrimMatPath),
        AssetDatabase.LoadAssetAtPath<Material>(ClawMatPath),
    };

    static Material EnsureMat(string path, string shaderName)
    {
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader sh = Shader.Find(shaderName);
        if (m == null)
        {
            m = new Material(sh);
            AssetDatabase.CreateAsset(m, path);
        }
        else if (m.shader != sh)
        {
            m.shader = sh;
        }
        return m;
    }

    static void SetIf(Material m, string prop, float value)
    {
        if (m.HasProperty(prop))
            m.SetFloat(prop, value);
    }

    // ================================================================== プレハブ

    static void BuildEquipPrefab(Mesh mesh, Vector3[] tips)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(EquipPrefabPath);
        try
        {
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = root.GetComponent<MeshRenderer>();
            mr.sharedMaterials = LoadMaterials();

            // 以前の自動当たり判定（MeshCollider）が残っていたら外す。当たりは前方ボックスで取る
            foreach (var mc in root.GetComponentsInChildren<MeshCollider>(true))
                Object.DestroyImmediate(mc);

            // 爪の先
            var tipTransforms = new Transform[tips.Length];
            for (int i = 0; i < tips.Length; i++)
            {
                string n = "ClawTip_" + i;
                Transform t = root.transform.Find(n);
                if (t == null)
                {
                    t = new GameObject(n).transform;
                    t.SetParent(root.transform, false);
                }
                // 先端ぴったりだと筋が細すぎるので、少し根元寄り
                t.localPosition = tips[i] - new Vector3(0.02f, 0f, 0.01f);
                t.localRotation = Quaternion.identity;
                tipTransforms[i] = t;
            }

            var fx = root.GetComponent<ClawGauntletFx>();
            if (fx == null)
                fx = root.AddComponent<ClawGauntletFx>();
            var so = new SerializedObject(fx);
            SerializedProperty arr = so.FindProperty("clawTips");
            arr.arraySize = tipTransforms.Length;
            for (int i = 0; i < tipTransforms.Length; i++)
                arr.GetArrayElementAtIndex(i).objectReferenceValue = tipTransforms[i];
            so.FindProperty("clawRenderer").objectReferenceValue = mr;
            so.FindProperty("clawMaterialIndex").intValue = SubClaw;
            var trailMat = AssetDatabase.LoadAssetAtPath<Material>(TrailMatPath);
            so.FindProperty("trailMaterial").objectReferenceValue = trailMat;
            so.FindProperty("swipeMaterial").objectReferenceValue = trailMat;
            SetClips(so.FindProperty("rakeSfxClips"), "SFX_Claw_Rake_01");
            SetClips(so.FindProperty("biteSfxClips"), "SFX_Claw_Bite_01");
            so.FindProperty("finisherSfx").objectReferenceValue = LoadClip("SFX_Claw_Shing_01");
            // 見えやすさ（2026-09-22 自分「爪をもっと大きく・光らせて」）
            so.FindProperty("glowIntensity").floatValue = 2.4f;
            so.FindProperty("trailWidth").floatValue = 0.06f;
            so.FindProperty("swipeLength").floatValue = 0.95f;
            so.FindProperty("swipeWidth").floatValue = 0.08f;
            so.FindProperty("swipeSpacing").floatValue = 0.14f;
            so.ApplyModifiedPropertiesWithoutUndo();

            root.name = "Knuckle";
            PrefabUtility.SaveAsPrefabAsset(root, EquipPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void BuildDropVisual(Mesh mesh)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(DropPrefabPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            vis.GetComponent<MeshFilter>().sharedMesh = mesh;
            vis.GetComponent<MeshRenderer>().sharedMaterials = LoadMaterials();
            // 爪を上に向けて立てる
            vis.localRotation = Quaternion.Euler(0f, 0f, 90f);
            vis.localPosition = new Vector3(0f, 0.3f, 0f);
            PrefabUtility.SaveAsPrefabAsset(root, DropPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void BuildIconPrefab(Mesh mesh)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(IconPrefabPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            vis.GetComponent<MeshFilter>().sharedMesh = mesh;
            vis.GetComponent<MeshRenderer>().sharedMaterials = LoadMaterials();
            // 爪が右上へ伸びる斜めの構図。手の甲をこちらへ
            vis.localRotation = Quaternion.Euler(0f, 0f, 40f);
            vis.localScale = Vector3.one * 2.0f;
            var prof = root.GetComponent<ItemIconBakeProfile>();
            prof.zoom = 0.5f;
            prof.tipFocus = 0f;
            prof.viewEuler = new Vector3(15f, -20f, 0f);
            PrefabUtility.SaveAsPrefabAsset(root, IconPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void UpdateItemData()
    {
        var d = AssetDatabase.LoadAssetAtPath<ItemData>(ItemDataPath);
        if (d == null)
            return;
        d.displayName = "竜爪ナックル";
        var swings = new List<AudioClip>();
        foreach (string n in SwingSfx)
        {
            AudioClip c = LoadClip(n);
            if (c != null)
                swings.Add(c);
        }
        d.swingSfxClips = swings.ToArray();
        d.swingSfxVolume = 0.7f;
        d.description = "拳にはめる竜の爪。凍った結晶の爪は、届く距離こそ拳ひとつ分だが、裂けば深い。";
        EditorUtility.SetDirty(d);
    }

    static AudioClip LoadClip(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>(SfxDir + name + ".wav");

    static void SetClips(SerializedProperty arr, params string[] names)
    {
        arr.arraySize = names.Length;
        for (int i = 0; i < names.Length; i++)
            arr.GetArrayElementAtIndex(i).objectReferenceValue = LoadClip(names[i]);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
#endif
