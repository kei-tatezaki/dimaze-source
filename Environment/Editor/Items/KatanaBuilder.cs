#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 刀（打刀〜妖刀）をコードで組み立てる。
/// DIMAZE > Items > Build Katana で、メッシュ・マテリアル・装備プレハブ・落ちている見た目・アイコン用プレハブ・アイテムデータまで作り直す。
///
/// ■ 元: Free Slash VFX 同梱の Low-Poly Katana（Katana_002.001）
///   刃・鎺・鍔・柄が 1 つのメッシュ・1 マテリアルなので、三角形の位置で 5 つに分ける:
///   0 柄 / 1 鍔 / 2 鎺（はばき） / 3 刃 / 4 刃文（刃先側の帯。光らせる）
///
/// ■ 座標: 鉄の剣（iron_Sword）と同じ向きにそろえる
///   +Y = 切っ先、X = 刃の幅（反りの向き）、Z = 刃の厚み。鍔が y = -0.03（鉄の剣の鍔と同じ高さ）
///   元の座標 (x, y, z) → (y, z, x) の順に入れ替える（巡回の入れ替えなので裏返らない）。倍率 2
/// </summary>
public static class KatanaBuilder
{
    const string SourceFbx = "Assets/Free Slash VFX/Model/Katana/Low-Poly Katana.fbx";
    const string SourceMeshName = "Katana_002.001";

    public const string ArtFolder = "Assets/_Project/RogueAI/Items/Art/Katana";
    public const string MeshPath = ArtFolder + "/Katana.mesh";
    public const string SayaMeshPath = ArtFolder + "/Katana_Saya.mesh";
    public const string SayaMatPath = ArtFolder + "/Katana_Saya.mat";
    const string SourceSayaMeshName = "Katana Saya_005.001";
    // fbx の中での鞘と刀の置き場所の差（鞘の頂点にこれを足すと、刀が納まった位置になる）
    static readonly Vector3 SayaToBlade = new Vector3(0f, 0.75f - 0.84f, 0.18f - (-0.30f));
    static float s_hx, s_hy;
    static readonly string[] MatNames = { "Katana_Tsuka", "Katana_Tsuba", "Katana_Habaki", "Katana_Blade", "Katana_Edge" };

    const string EquipPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/Equippables/Katana.prefab";
    const string DropPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_Katana.prefab";
    const string IconPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_Katana.prefab";
    const string ItemDataPath = "Assets/_Project/RogueAI/Items/Data/Item_Katana.asset";

    const string IronEquip = "Assets/_Project/RogueAI/Items/Prefabs/Equippables/iron_Sword.prefab";
    const string IronDrop = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_ironSword.prefab";
    const string IronIcon = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_ironSword.prefab";
    const string IronData = "Assets/_Project/RogueAI/Items/Data/iron_Sword.asset";

    const string SlashPrefabPath = "Assets/_Project/RogueAI/Skills/Prefabs/PlayerSwordQiWave.prefab";
    const string CutVfxPath = "Assets/Free Slash VFX/Prefabs/Impact.prefab";
    const string CutSfxPath = "Assets/_Project/RogueAI/Audio/Sound/Banja/_candidates/02_cut_magic/Banja_Parry_A_Sharp.wav";
    const string SfxDir = "Assets/_Project/RogueAI/Audio/Weapons/Katana/";

    const float Scale = 2f;
    const float GuardY = -0.03f;
    const float SrcTsubaZ = -0.005f;     // 元メッシュの鍔の中心（z）
    const float SrcTsukaEndZ = -0.035f;  // これより後ろが柄
    const float SrcTsubaEndZ = 0.02f;    // 鍔の前の端
    const float SrcHabakiEndZ = 0.066f;  // 鎺の前の端＝刃の根元
    const float EdgeBand = 0.4f;         // 刃の幅のうち、刃先側この割合を刃文にする

    public static Vector3 LastBladeBase, LastBladeTip;
    public static string LastReport = "";

    [MenuItem("DIMAZE/Items/Build Katana")]
    public static void BuildAll()
    {
        EnsureFolder(ArtFolder);
        Mesh mesh = BuildMesh(out Vector3 bladeBase, out Vector3 bladeTip);
        LastBladeBase = bladeBase;
        LastBladeTip = bladeTip;
        Material[] mats = BuildMaterials();
        Mesh saya = BuildSayaMesh();
        Material sayaMat = EnsureMat(SayaMatPath, "DIMAZE/Character");
        sayaMat.SetColor("_BaseColor", new Color(0.06f, 0.05f, 0.07f));
        CellDefaults(sayaMat);
        sayaMat.SetColor("_RimColor", Color.white);
        SetIf(sayaMat, "_RimIntensity", 0.5f);
        EditorUtility.SetDirty(sayaMat);
        s_saya = saya;
        s_sayaMat = sayaMat;
        BuildEquipPrefab(mesh, mats, bladeBase, bladeTip);
        BuildDropPrefab(mesh, mats, bladeBase, bladeTip);
        BuildIconPrefab(mesh, mats);
        BuildItemData();
        AssetDatabase.SaveAssets();

        Material edge = AssetDatabase.LoadAssetAtPath<Material>(ArtFolder + "/" + MatNames[KatanaFx.SubEdge] + ".mat");
        if (edge != null && !edge.IsKeywordEnabled("_EMISSION"))
        {
            edge.EnableKeyword("_EMISSION");
            EditorUtility.SetDirty(edge);
            AssetDatabase.SaveAssets();
        }
        Debug.Log("[KatanaBuilder] 刀を作り直しました。" + LastReport);
    }

    // ================================================================== メッシュ

    static Mesh LoadSourceMesh()
    {
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(SourceFbx))
            if (o is Mesh m && m.name == SourceMeshName)
                return m;
        return null;
    }

    public static Mesh BuildMesh(out Vector3 bladeBase, out Vector3 bladeTip)
    {
        Mesh src = LoadSourceMesh();
        bladeBase = bladeTip = Vector3.zero;
        if (src == null)
        {
            Debug.LogError("[KatanaBuilder] 元のメッシュが見つかりません: " + SourceFbx);
            return null;
        }

        Vector3[] v = src.vertices;
        Vector3[] n = src.normals;
        Vector2[] uv = src.uv;
        int[] tris = src.triangles;

        // 柄の中心（x, y）を軸に合わせる
        double cx = 0, cy = 0;
        int cn = 0;
        float zMax = float.MinValue;
        foreach (Vector3 p in v)
        {
            if (p.z < SrcTsukaEndZ - 0.02f)
            {
                cx += p.x;
                cy += p.y;
                cn++;
            }
            zMax = Mathf.Max(zMax, p.z);
        }
        float hx = cn > 0 ? (float)(cx / cn) : 0f;
        float hy = cn > 0 ? (float)(cy / cn) : 0f;
        s_hx = hx;
        s_hy = hy;

        // 刃の輪切りごとの幅（y の最小・最大）
        const int Bins = 48;
        float z0 = SrcHabakiEndZ, z1 = zMax;
        float[] ymin = new float[Bins], ymax = new float[Bins];
        for (int i = 0; i < Bins; i++)
        {
            ymin[i] = float.MaxValue;
            ymax[i] = float.MinValue;
        }
        foreach (Vector3 p in v)
        {
            if (p.z < z0)
                continue;
            int b = Mathf.Clamp((int)((p.z - z0) / (z1 - z0) * Bins), 0, Bins - 1);
            ymin[b] = Mathf.Min(ymin[b], p.y);
            ymax[b] = Mathf.Max(ymax[b], p.y);
        }
        for (int i = 0; i < Bins; i++)
        {
            if (ymin[i] <= ymax[i])
                continue;
            int j = i > 0 ? i - 1 : i + 1; // 空いた輪切りは隣から
            ymin[i] = ymin[Mathf.Clamp(j, 0, Bins - 1)];
            ymax[i] = ymax[Mathf.Clamp(j, 0, Bins - 1)];
        }

        // 反りの向き: 根元より切っ先の中心が +y にあれば、刃（反りの外側）は -y 側
        float midRoot = (ymin[2] + ymax[2]) * 0.5f;
        float midTip = (ymin[Bins - 6] + ymax[Bins - 6]) * 0.5f;
        bool edgeIsLowY = midTip > midRoot;

        var lists = new List<int>[5];
        for (int i = 0; i < 5; i++)
            lists[i] = new List<int>();

        for (int t = 0; t < tris.Length; t += 3)
        {
            Vector3 a = v[tris[t]], b = v[tris[t + 1]], c = v[tris[t + 2]];
            Vector3 m = (a + b + c) / 3f;
            int sub;
            if (m.z < SrcTsukaEndZ) sub = KatanaFx.SubTsuka;
            else if (m.z < SrcTsubaEndZ) sub = KatanaFx.SubTsuba;
            else if (m.z < SrcHabakiEndZ) sub = KatanaFx.SubHabaki;
            else
            {
                int bin = Mathf.Clamp((int)((m.z - z0) / (z1 - z0) * Bins), 0, Bins - 1);
                float w = Mathf.Max(1e-5f, ymax[bin] - ymin[bin]);
                float f = (m.y - ymin[bin]) / w;
                bool edge = edgeIsLowY ? f < EdgeBand : f > 1f - EdgeBand;
                sub = edge ? KatanaFx.SubEdge : KatanaFx.SubBlade;
            }
            lists[sub].Add(tris[t]);
            lists[sub].Add(tris[t + 1]);
            lists[sub].Add(tris[t + 2]);
        }

        var nv = new Vector3[v.Length];
        var nn = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 p = v[i];
            nv[i] = new Vector3((p.y - hy) * Scale, (p.z - SrcTsubaZ) * Scale + GuardY, (p.x - hx) * Scale);
            Vector3 q = n != null && n.Length == v.Length ? n[i] : Vector3.up;
            nn[i] = new Vector3(q.y, q.z, q.x);
        }

        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        bool isNew = mesh == null;
        if (isNew)
            mesh = new Mesh();
        mesh.Clear();
        mesh.name = "Katana";
        mesh.vertices = nv;
        mesh.normals = nn;
        if (uv != null && uv.Length == v.Length)
            mesh.uv = uv;
        mesh.subMeshCount = 5;
        for (int i = 0; i < 5; i++)
            mesh.SetTriangles(lists[i], i);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        if (isNew)
            AssetDatabase.CreateAsset(mesh, MeshPath);
        else
            EditorUtility.SetDirty(mesh);

        // 刀身の根元と切っ先（新しい座標）
        float baseMid = (ymin[1] + ymax[1]) * 0.5f;
        bladeBase = new Vector3((baseMid - hy) * Scale, (z0 + 0.03f - SrcTsubaZ) * Scale + GuardY, 0f);
        float tipMid = (ymin[Bins - 2] + ymax[Bins - 2]) * 0.5f;
        bladeTip = new Vector3((tipMid - hy) * Scale, (z1 - 0.02f - SrcTsubaZ) * Scale + GuardY, 0f);

        LastReport = $" 三角形: 柄 {lists[0].Count / 3} / 鍔 {lists[1].Count / 3} / 鎺 {lists[2].Count / 3} / 刃 {lists[3].Count / 3} / 刃文 {lists[4].Count / 3}"
            + $"  刃先の側: {(edgeIsLowY ? "-y" : "+y")}  長さ {mesh.bounds.size.y:F2}";
        return mesh;
    }

    static Mesh s_saya;
    static Material s_sayaMat;

    /// <summary>鞘。刀と同じ入れ替え・倍率で、刀が納まった位置に合わせる（口が鍔の前、先が +Y）。</summary>
    static Mesh BuildSayaMesh()
    {
        Mesh src = null;
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(SourceFbx))
            if (o is Mesh m && m.name == SourceSayaMeshName)
                src = m;
        if (src == null)
            return null;
        Vector3[] v = src.vertices;
        Vector3[] n = src.normals;
        var nv = new Vector3[v.Length];
        var nn = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 p = v[i] + SayaToBlade;
            nv[i] = new Vector3((p.y - s_hy) * Scale, (p.z - SrcTsubaZ) * Scale + GuardY, (p.x - s_hx) * Scale);
            Vector3 q = n != null && n.Length == v.Length ? n[i] : Vector3.up;
            nn[i] = new Vector3(q.y, q.z, q.x);
        }
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(SayaMeshPath);
        bool isNew = mesh == null;
        if (isNew)
            mesh = new Mesh();
        mesh.Clear();
        mesh.name = "Katana_Saya";
        mesh.vertices = nv;
        mesh.normals = nn;
        mesh.uv = src.uv;
        mesh.triangles = src.triangles;
        mesh.RecalculateBounds();
        if (isNew)
            AssetDatabase.CreateAsset(mesh, SayaMeshPath);
        else
            EditorUtility.SetDirty(mesh);
        return mesh;
    }

    // ================================================================== マテリアル

    static Material[] BuildMaterials()
    {
        KatanaFx.Look common = KatanaFx.CreateDefaultLooks()[0];
        var mats = new Material[5];

        mats[0] = EnsureMat(MatPath(0), "DIMAZE/Character");
        mats[0].SetColor("_BaseColor", common.tsuka);
        CellDefaults(mats[0]);

        mats[1] = EnsureMat(MatPath(1), "DIMAZE/Character");
        mats[1].SetColor("_BaseColor", common.tsuba);
        CellDefaults(mats[1]);

        mats[2] = EnsureMat(MatPath(2), "DIMAZE/Character");
        mats[2].SetColor("_BaseColor", Color.Lerp(common.tsuba, Color.white, 0.25f));
        CellDefaults(mats[2]);

        // 刃もキャラと同じセル調（URP/Lit の金属だと暗い所で黒く沈んだ）。縁の光で鋼らしさを出す
        mats[3] = EnsureMat(MatPath(3), "DIMAZE/Character");
        mats[3].SetColor("_BaseColor", common.blade);
        CellDefaults(mats[3]);
        mats[3].SetColor("_RimColor", Color.white);
        SetIf(mats[3], "_RimIntensity", 0.6f);

        // 刃文は光らせられるように発光を入れておく（色と強さはレア度で KatanaFx が上書き）
        mats[4] = EnsureMat(MatPath(4), "DIMAZE/Character");
        mats[4].SetColor("_BaseColor", common.edge);
        CellDefaults(mats[4]);
        mats[4].SetColor("_RimColor", Color.white);
        SetIf(mats[4], "_RimIntensity", 0.6f);
        SetIf(mats[4], "_UseEmission", 1f);
        mats[4].EnableKeyword("_EMISSION");
        mats[4].EnableKeyword("_USEEMISSION_ON");
        mats[4].globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        mats[4].SetColor("_EmissionColor", Color.black);

        foreach (Material m in mats)
            EditorUtility.SetDirty(m);
        return mats;
    }

    static string MatPath(int i) => ArtFolder + "/" + MatNames[i] + ".mat";

    static void CellDefaults(Material m)
    {
        SetIf(m, "_AlbedoGamma", 1f);
        SetIf(m, "_AlbedoFloor", 0f);
    }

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
            m.shader = sh;
        return m;
    }

    static void SetIf(Material m, string prop, float value)
    {
        if (m.HasProperty(prop))
            m.SetFloat(prop, value);
    }

    // ================================================================== プレハブ

    static void CopyIfMissing(string from, string to)
    {
        if (AssetDatabase.LoadAssetAtPath<Object>(to) == null)
            AssetDatabase.CopyAsset(from, to);
    }

    static Transform EnsureChild(Transform root, string name, Vector3 localPos)
    {
        Transform t = root.Find(name);
        if (t == null)
        {
            t = new GameObject(name).transform;
            t.SetParent(root, false);
        }
        t.localPosition = localPos;
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
        return t;
    }

    static void BuildEquipPrefab(Mesh mesh, Material[] mats, Vector3 bladeBase, Vector3 bladeTip)
    {
        CopyIfMissing(IronEquip, EquipPrefabPath);
        GameObject root = PrefabUtility.LoadPrefabContents(EquipPrefabPath);
        try
        {
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = root.GetComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            foreach (var mc in root.GetComponentsInChildren<MeshCollider>(true))
                Object.DestroyImmediate(mc);

            Transform b = EnsureChild(root.transform, "BladeBase", bladeBase);
            Transform t = EnsureChild(root.transform, "BladeTip", bladeTip);
            ConfigureFx(root, mr, b, t, full: true);

            root.name = "Katana";
            PrefabUtility.SaveAsPrefabAsset(root, EquipPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void ConfigureFx(GameObject host, MeshRenderer mr, Transform bladeBase, Transform bladeTip, bool full)
    {
        var fx = host.GetComponent<KatanaFx>();
        if (fx == null)
            fx = host.AddComponent<KatanaFx>();
        var so = new SerializedObject(fx);
        so.FindProperty("bodyRenderer").objectReferenceValue = mr;
        so.FindProperty("bladeBase").objectReferenceValue = bladeBase;
        so.FindProperty("bladeTip").objectReferenceValue = bladeTip;
        if (full)
        {
            var slash = AssetDatabase.LoadAssetAtPath<GameObject>(SlashPrefabPath);
            so.FindProperty("slashPrefab").objectReferenceValue = slash != null ? slash.GetComponent<PlayerSwordQiProjectile>() : null;
            so.FindProperty("cutVfxPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(CutVfxPath);
            SetClipArray(so.FindProperty("cutSfxClips"), AssetDatabase.LoadAssetAtPath<AudioClip>(CutSfxPath));
            so.FindProperty("sheatheSfx").objectReferenceValue = LoadSfx("SFX_Katana_Sheathe_01");
            SetClipArray(so.FindProperty("iaiSfx"), LoadSfx("SFX_Katana_Iai_Shing_01"));
            so.FindProperty("equipSfx").objectReferenceValue = LoadSfx("SFX_Katana_Draw_01");
            so.FindProperty("sayaMesh").objectReferenceValue = s_saya;
            so.FindProperty("sayaMaterial").objectReferenceValue = s_sayaMat;
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static AudioClip LoadSfx(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>(SfxDir + name + ".wav");

    static void SetClipArray(SerializedProperty arr, params AudioClip[] clips)
    {
        var list = new List<AudioClip>();
        foreach (AudioClip c in clips)
            if (c != null)
                list.Add(c);
        arr.arraySize = list.Count;
        for (int i = 0; i < list.Count; i++)
            arr.GetArrayElementAtIndex(i).objectReferenceValue = list[i];
    }

    static MeshFilter FindVisual(GameObject root)
    {
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            if (mf.gameObject != root && mf.GetComponent<ParticleSystem>() == null)
                return mf;
        return null;
    }

    static void BuildDropPrefab(Mesh mesh, Material[] mats, Vector3 bladeBase, Vector3 bladeTip)
    {
        CopyIfMissing(IronDrop, DropPrefabPath);
        GameObject root = PrefabUtility.LoadPrefabContents(DropPrefabPath);
        try
        {
            MeshFilter mf = FindVisual(root);
            if (mf != null)
            {
                mf.gameObject.name = "Visual";
                mf.sharedMesh = mesh;
                var mr = mf.GetComponent<MeshRenderer>();
                mr.sharedMaterials = mats;
                Transform b = EnsureChild(mf.transform, "BladeBase", bladeBase);
                Transform t = EnsureChild(mf.transform, "BladeTip", bladeTip);
                ConfigureFx(mf.gameObject, mr, b, t, full: false);
            }
            // 鉄の剣の複製なので、拾ったときのアイテムを刀に差し替える（しないと鉄の剣になる）
            var drop = root.GetComponent<WorldDroppedItem>();
            if (drop != null)
            {
                var dso = new SerializedObject(drop);
                dso.FindProperty("itemId").stringValue = "katana";
                dso.FindProperty("itemData").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ItemData>(ItemDataPath);
                dso.ApplyModifiedPropertiesWithoutUndo();
            }
            root.name = "DropItem_Katana";
            PrefabUtility.SaveAsPrefabAsset(root, DropPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void BuildIconPrefab(Mesh mesh, Material[] mats)
    {
        CopyIfMissing(IronIcon, IconPrefabPath);
        GameObject root = PrefabUtility.LoadPrefabContents(IconPrefabPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            if (vis != null)
            {
                vis.GetComponent<MeshFilter>().sharedMesh = mesh;
                vis.GetComponent<MeshRenderer>().sharedMaterials = mats;
            }
            root.name = "Icon_Katana";
            PrefabUtility.SaveAsPrefabAsset(root, IconPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ================================================================== アイテムデータ

    static AnimationClip LoadClip(string name)
    {
        foreach (string g in AssetDatabase.FindAssets(name + " t:AnimationClip"))
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g)))
                if (o is AnimationClip c && c.name == name)
                    return c;
        return null;
    }

    static void BuildItemData()
    {
        CopyIfMissing(IronData, ItemDataPath);
        var d = AssetDatabase.LoadAssetAtPath<ItemData>(ItemDataPath);
        if (d == null)
            return;

        d.itemId = "katana";
        d.displayName = "刀";
        d.rarityDisplayNames = new[] { "打刀", "業物", "名刀", "大業物", "妖刀" };
        d.description = "反りの深い片刃の刀。抜く一瞬にすべてを乗せる。";
        d.rarity = ItemRarity.Common;
        d.iconPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(IconPrefabPath);
        d.worldDropPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DropPrefabPath);
        d.baseSellPrice = 150;
        d.baseBuyPrice = 220;

        var so = new SerializedObject(d);
        so.FindProperty("weaponKind").enumValueIndex = (int)WeaponKind.Sword;
        so.FindProperty("weaponBodyPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(EquipPrefabPath);
        so.FindProperty("weaponPower").floatValue = 7f;
        so.FindProperty("weaponAttackAnimSpeed").floatValue = 1.45f;
        so.FindProperty("attackRange").floatValue = 1.9f;
        so.FindProperty("attackWidth").floatValue = 1.35f;
        so.FindProperty("downPoint").floatValue = 18f;
        so.FindProperty("attackClip1").objectReferenceValue = LoadClip("hero_sword_slash1");
        so.FindProperty("attackClip2").objectReferenceValue = LoadClip("hero_sword_slash2");
        // 3 段目は専用の居合い（DIMAZE > Animation > Build Katana Iai Clip）。まだ無ければ仮に finish_v2
        so.FindProperty("attackClip3").objectReferenceValue = LoadClip("hero_katana_iai") ?? LoadClip("hero_sword_finish_v2");
        SetClipArray(so.FindProperty("swingSfxClips"),
            LoadSfx("SFX_Katana_Swing_01"), LoadSfx("SFX_Katana_Swing_02"), LoadSfx("SFX_Katana_Swing_03"));
        so.FindProperty("swingSfxVolume").floatValue = 0.75f;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(d);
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
