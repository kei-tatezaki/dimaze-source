#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// ゴロツキの籠手（2026-11-13 本人「ごろつきのこてを作ろう。見た目は殻をそのまま使って、こてを調べて、参考にして作って欲しい」）。
/// DIMAZE > Items > Build Gorotsuki Gauntlet で、メッシュ・装備プレハブ・落ちている見た目・アイコン・道具データを作る（作り直す）。
///
/// ■ 参考にした籠手
///   ・篠籠手（しのごて）: 細い板を腕に沿って並べる → ゴロツキの殻の帯（頭から尻へ並んだ板）を、そのまま前腕に沿って並べる
///   ・手甲（てっこう）: 手の甲を覆う板 → 殻の一番頭側の帯が拳の甲に来る
///   ・西洋の籠手（ミトン型）: 手首の筒＋甲の板＋指の板が重なって曲がる → 帯どうしが少しずつ重なる並びは殻のまま
///   出典: Romance of Men「Samurai Arm Armor Kote」・The Met「Mitten Gauntlet」
///
/// ■ 作り方
///   ・殻の形はそのまま（GorotsukiShellPlates.BakePlatesMesh で板だけを取り出す。棘も残す）。材質も殻と同じ
///   ・殻の長さの向き（頭→尻）を前腕の向き（拳→肘）に、殻の背（上）を手の甲の側に向ける
///   ・幅と高さは同じ倍率（形を崩さない）。長さだけ前腕に合わせて伸ばす
///
/// ■ メッシュの座標（ローカル・竜爪ナックルと同じ。手に付けるとき 0.4 倍）
///   +X = 殴る向き、Y = 指の並び、-Z = 手の甲、+Z = 手のひら。原点 = 手のひらの中
///   握った拳はおよそ x -0.13〜0.11 / y -0.09〜0.09 / z -0.10〜0.10
/// </summary>
public static class GorotsukiGauntletBuilder
{
    public const string ItemId = GorotsukiGauntletDrop.ItemId;
    const string GorotsukiPrefabPath = "Assets/_Project/RogueAI/Characters/Enemies/Gorotsuki/ゴロツキ.prefab";
    const string ArtFolder = "Assets/_Project/RogueAI/Items/Art/GorotsukiGauntlet";
    const string MeshPath = ArtFolder + "/GorotsukiGauntlet.mesh";

    const string SrcEquip = "Assets/_Project/RogueAI/Items/Prefabs/Equippables/Knuckle.prefab";
    const string SrcDrop = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_Knuckle.prefab";
    const string SrcIcon = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_Knuckle.prefab";
    const string SrcItem = "Assets/_Project/RogueAI/Items/Data/Item_Knuckle.asset";

    const string EquipPath = "Assets/_Project/RogueAI/Items/Prefabs/Equippables/GorotsukiGauntlet.prefab";
    const string DropPath = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_GorotsukiGauntlet.prefab";
    const string IconPath = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_GorotsukiGauntlet.prefab";
    // 後から足した道具は Resources/ItemDataExtra（ItemBox はブートシーンにあり、その一覧は書き換えない）
    const string ItemPath = "Assets/_Project/RogueAI/Items/Resources/ItemDataExtra/Item_GorotsukiGauntlet.asset";

    // 形（メッシュの単位。上の座標の説明を参照）
    public static float HeadX = 0.10f;      // 一番頭側の帯の先（拳頭の少し先）
    public static float Length = 0.72f;     // 拳頭から肘の手前まで
    public static float Width = 0.30f;      // 殻の幅 → 前腕をくるむ幅
    public static float FeetZ = 0.06f;      // 殻の裾（手のひら側へ少し回り込む）

    /// <summary>
    /// 1 回の殴りの攻撃力。3 段攻撃を 3 回＝9 発で普通のゴロツキ（最小版の体力 240）が倒れるように測って決めた（2026-11-13）。
    /// 竜爪ナックルと同じ 68 だと 1 回の 3 段で 19+24+33＝76。74 で約 83 → 3 回で 248（8 発では倒れない）。
    /// </summary>
    public static float PlayerFixedAttack = 74f;
    /// <summary>
    /// 殴りでダウンゲージを溜めない。竜爪ナックルの 14 だと 4 発目でダウンし、ダウン中は 2〜3 倍入って 6 発で倒れていた
    /// （「3 段を 3 回」が崩れる）。ダウンはスペルイーターで吸い取ったときのものにする。
    /// </summary>
    public static float DownPoint = 0f;

    [MenuItem("DIMAZE/Items/Build Gorotsuki Gauntlet")]
    public static void BuildAll()
    {
        EnsureFolder(ArtFolder);
        Material shellMat;
        Mesh mesh = BuildMesh(out shellMat);
        if (mesh == null) { Debug.LogError("[GorotsukiGauntlet] 殻のメッシュが取れなかった"); return; }
        var mats = new[] { shellMat };
        CopyIfMissing(SrcEquip, EquipPath);
        CopyIfMissing(SrcDrop, DropPath);
        CopyIfMissing(SrcIcon, IconPath);
        CopyIfMissing(SrcItem, ItemPath);
        AssetDatabase.SaveAssets();
        var item = AssetDatabase.LoadAssetAtPath<ItemData>(ItemPath);
        BuildEquip(mesh, mats);
        BuildDrop(mesh, mats, item);
        BuildIcon(mesh, mats);
        Sprite icon = BakeIconSprite(mesh, shellMat);
        UpdateItem(item, icon);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[GorotsukiGauntlet] 作った: 頂点 {mesh.vertexCount}・{ItemPath}");
    }

    // Blender で殻の帯を 1 枚ずつ前腕に並べたもの（2026-11-13 本人「甲羅を一枚一枚剥がして、それをしっかり配置するか、blender でやるか」→ Blender）。
    // 有れば、下の自動の並べ方より優先する。元の .blend は ClaudeTmp~/gauntlet_blend/GorotsukiGauntlet.blend
    const string PlatesTxtPath = ArtFolder + "/GorotsukiGauntlet_Plates.obj.txt";

    /// <summary>Blender から書き出した板の並び（座標は装備の空間そのまま）を読む。無ければ null。</summary>
    static Mesh LoadBlenderPlates()
    {
        string full = System.IO.Path.GetFullPath(PlatesTxtPath);
        if (!System.IO.File.Exists(full)) return null;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var tri = new List<int>();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        foreach (string raw in System.IO.File.ReadAllLines(full))
        {
            if (raw.Length < 2 || raw[0] == '#') continue;
            string[] a = raw.Split(' ');
            switch (a[0])
            {
                case "v": v.Add(new Vector3(float.Parse(a[1], ci), float.Parse(a[2], ci), float.Parse(a[3], ci))); break;
                case "vt": uv.Add(new Vector2(float.Parse(a[1], ci), float.Parse(a[2], ci))); break;
                case "vn": n.Add(new Vector3(float.Parse(a[1], ci), float.Parse(a[2], ci), float.Parse(a[3], ci))); break;
                // 右手系（Blender）から左手系（Unity）へ鏡写しにしたので、巻きを逆にする
                case "f": tri.Add(int.Parse(a[1])); tri.Add(int.Parse(a[3])); tri.Add(int.Parse(a[2])); break;
            }
        }
        if (v.Count == 0) return null;
        var m = new Mesh { name = "GorotsukiGauntlet_Blender" };
        if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(v); if (uv.Count == v.Count) m.SetUVs(0, uv); if (n.Count == v.Count) m.SetNormals(n);
        m.SetTriangles(tri, 0);
        m.RecalculateBounds();
        return m;
    }

    public static Mesh BuildMesh(out Material shellMat)
    {
        shellMat = null;
        Mesh fromBlender = LoadBlenderPlates();
        if (fromBlender != null)
        {
            var gp = AssetDatabase.LoadAssetAtPath<GameObject>(GorotsukiPrefabPath);
            var sp = gp != null ? gp.GetComponentInChildren<GorotsukiShellPlates>(true) : null;
            if (sp != null) shellMat = new SerializedObject(sp).FindProperty("shellMaterial").objectReferenceValue as Material;
            var asset = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            bool fresh = asset == null;
            if (fresh) asset = new Mesh();
            asset.Clear();
            asset.name = "GorotsukiGauntlet";
            asset.indexFormat = fromBlender.indexFormat;
            asset.vertices = fromBlender.vertices; asset.normals = fromBlender.normals; asset.uv = fromBlender.uv; asset.triangles = fromBlender.triangles;
            asset.RecalculateBounds(); asset.RecalculateTangents();
            Object.DestroyImmediate(fromBlender);
            if (fresh) AssetDatabase.CreateAsset(asset, MeshPath); else EditorUtility.SetDirty(asset);
            return asset;
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GorotsukiPrefabPath);
        if (prefab == null) return null;
        var srcPlates = prefab.GetComponentInChildren<GorotsukiShellPlates>(true);
        if (srcPlates != null) shellMat = new SerializedObject(srcPlates).FindProperty("shellMaterial").objectReferenceValue as Material;

        Mesh baked = null; Vector3 bodyCenter = Vector3.zero;
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var plates = go.GetComponentInChildren<GorotsukiShellPlates>(true);
            if (plates != null) baked = plates.BakePlatesMesh(out bodyCenter);
            if (shellMat == null)
            {
                var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr != null) shellMat = smr.sharedMaterial;
            }
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
        if (baked == null) return null;

        Vector3[] v = baked.vertices; Vector3[] n = baked.normals; int[] tri = baked.triangles; Vector2[] uv = baked.uv;
        Vector3 mn = v[0], mx = v[0], mean = Vector3.zero;
        foreach (var p in v) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); mean += p; }
        mean /= v.Length;
        // 殻の背の向き: 殻は体より上にある（体の真ん中から板の真ん中へ）
        float up = mean.y >= bodyCenter.y ? 1f : -1f;
        float sL = Length / Mathf.Max(1e-5f, mx.z - mn.z);
        float sW = Width / Mathf.Max(1e-5f, mx.x - mn.x);
        float cx = (mn.x + mx.x) * 0.5f;
        float feet = up > 0f ? mn.y : -mx.y;
        var outV = new Vector3[v.Length]; var outN = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 p = v[i];
            float h = up * p.y - feet;
            outV[i] = new Vector3(HeadX - (mx.z - p.z) * sL, -(p.x - cx) * sW, FeetZ - h * sW);
            Vector3 q = n[i];
            outN[i] = new Vector3(q.z / sL, -q.x / sW, -up * q.y / sW).normalized;
        }
        // 向きを替えたので、鏡になっていれば三角形の巻きを戻す（X=sL·z, Y=-sW·x, Z=-up·sW·y の行列式の符号は up）
        if (up < 0f)
            for (int i = 0; i + 2 < tri.Length; i += 3) { int t = tri[i + 1]; tri[i + 1] = tri[i + 2]; tri[i + 2] = t; }

        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        bool isNew = mesh == null;
        if (isNew) mesh = new Mesh();
        mesh.Clear();
        mesh.name = "GorotsukiGauntlet";
        if (outV.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = outV; mesh.normals = outN; mesh.uv = uv; mesh.triangles = tri;
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        Object.DestroyImmediate(baked);
        if (isNew) AssetDatabase.CreateAsset(mesh, MeshPath); else EditorUtility.SetDirty(mesh);
        return mesh;
    }

    static void BuildEquip(Mesh mesh, Material[] mats)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(EquipPath);
        try
        {
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            root.GetComponent<MeshRenderer>().sharedMaterials = mats;
            // 竜爪の演出（爪の光の筋・引っかき傷）は外す
            foreach (var fx in root.GetComponentsInChildren<ClawGauntletFx>(true)) Object.DestroyImmediate(fx);
            var drop = new List<GameObject>();
            foreach (Transform t in root.transform) if (t.name.StartsWith("ClawTip_")) drop.Add(t.gameObject);
            foreach (var g in drop) Object.DestroyImmediate(g);
            foreach (var mc in root.GetComponentsInChildren<MeshCollider>(true)) Object.DestroyImmediate(mc);
            root.name = "GorotsukiGauntlet";
            PrefabUtility.SaveAsPrefabAsset(root, EquipPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void BuildDrop(Mesh mesh, Material[] mats, ItemData item)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(DropPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            if (vis != null)
            {
                vis.GetComponent<MeshFilter>().sharedMesh = mesh;
                vis.GetComponent<MeshRenderer>().sharedMaterials = mats;
                // 甲を上にして寝かせる（殻の背が見える）
                vis.localRotation = Quaternion.Euler(90f, 0f, 0f);
                vis.localPosition = new Vector3(0f, 0.25f, 0f);
            }
            var w = root.GetComponentInChildren<WorldDroppedItem>(true);
            if (w != null)
            {
                var so = new SerializedObject(w);
                so.FindProperty("itemId").stringValue = ItemId;
                so.FindProperty("itemData").objectReferenceValue = item;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            root.name = "DropItem_GorotsukiGauntlet";
            PrefabUtility.SaveAsPrefabAsset(root, DropPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void BuildIcon(Mesh mesh, Material[] mats)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(IconPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            if (vis != null)
            {
                vis.GetComponent<MeshFilter>().sharedMesh = mesh;
                vis.GetComponent<MeshRenderer>().sharedMaterials = mats;
                // 拳が右上へ向く斜めの構図。殻の背（手の甲）をこちらへ
                vis.localRotation = Quaternion.Euler(-90f, 0f, 35f);
                vis.localScale = Vector3.one * 1.6f;
            }
            root.name = "Icon_GorotsukiGauntlet";
            PrefabUtility.SaveAsPrefabAsset(root, IconPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    const string IconPngPath = ArtFolder + "/GorotsukiGauntlet_Icon.png";

    /// <summary>手持ち・バッグのアイコンの絵（竜爪ナックルと同じく png の Sprite）。殻の背と棘が見える斜めの向きで撮る。</summary>
    static Sprite BakeIconSprite(Mesh mesh, Material mat)
    {
        const int size = 256;
        var scene = EditorSceneManager.NewPreviewScene();
        var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
        try
        {
            var go = new GameObject("Gauntlet");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.transform.rotation = Quaternion.Euler(0f, 0f, 35f) * Quaternion.Euler(-70f, 0f, 0f);
            var lg = new GameObject("Light");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lg, scene);
            var light = lg.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.6f;
            lg.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            var cg = new GameObject("Cam");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cg, scene);
            var cam = cg.AddComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = true;
            Bounds b = go.GetComponent<MeshRenderer>().bounds;
            cam.orthographicSize = Mathf.Max(b.extents.x, b.extents.y) * 1.08f;
            cam.transform.position = b.center - Vector3.forward * (b.extents.magnitude + 1f);
            cam.transform.rotation = Quaternion.identity;
            cam.nearClipPlane = 0.01f; cam.farClipPlane = b.extents.magnitude * 2f + 3f;
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            System.IO.File.WriteAllBytes(IconPngPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(rt);
        }
        AssetDatabase.ImportAsset(IconPngPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(IconPngPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(IconPngPath);
    }

    static void UpdateItem(ItemData d, Sprite icon)
    {
        if (d == null) return;
        d.itemId = ItemId;
        d.displayName = "ゴロツキの籠手";
        d.description = "ゴロツキの殻を前腕に沿って並べた籠手。殴っても殻は鳴るだけで割れない。";
        d.rarityDisplayNames = new string[0];
        d.iconPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(IconPath);
        d.icon = icon;
        var so = new SerializedObject(d);
        so.FindProperty("weaponBodyPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(EquipPath);
        so.FindProperty("worldDropPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(DropPath);
        so.FindProperty("playerFixedAttack").floatValue = PlayerFixedAttack;
        so.FindProperty("downPoint").floatValue = DownPoint;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(d);
    }

    static void CopyIfMissing(string src, string dst)
    {
        if (AssetDatabase.LoadMainAssetAtPath(dst) != null) return;
        EnsureFolder(System.IO.Path.GetDirectoryName(dst).Replace('\\', '/'));
        if (!AssetDatabase.CopyAsset(src, dst)) Debug.LogError($"[GorotsukiGauntlet] 写せなかった: {src} → {dst}");
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
#endif
