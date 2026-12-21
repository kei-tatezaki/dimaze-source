#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 拠点を直す素材を、普通のアイテムにする（2026-11-17。本人「素材もアイテムとしてバックパックに拾われるようにしよう」）。
/// DIMAZE > Items > Build Sanctum Materials で、道具データ・落ちている見た目・アイコンを作る（作り直す）。
/// 見た目は、基本の形から組んだ素材の模型（Sanctum2/Materials の S2_Mat_○○。BuildMaterialModels で作る）。
/// 素材を足す時は、下の <see cref="Defs"/> に 1 行足して、文言（item.{id}.name / .desc）を GameStrings に足す。
/// </summary>
public static class SanctumMaterialItemBuilder
{
    sealed class Def
    {
        public string id, prefabName, nameJa, descJa;
        public Vector3 iconEuler;
        public ItemRarity rarity;
        public int sell;
        public Def(string id, string prefabName, string nameJa, string descJa, Vector3 iconEuler, ItemRarity rarity, int sell)
        { this.id = id; this.prefabName = prefabName; this.nameJa = nameJa; this.descJa = descJa; this.iconEuler = iconEuler; this.rarity = rarity; this.sell = sell; }
    }

    // 2026-11-17 本人「日よけの布とかランタンとか、すでに形になってるものじゃなくて、木とかネジ、歯車、布、鉄とかにしたい。
    // 重要なものはレア度の高い布とか。売れるようにもすれば使い道もあるし、ほかの使い道もいずれ出せばいい」
    // → 形になった部品（枕・毛布・日よけ…）はやめて、どこにでも使える素材にした。前の部品の道具データは残っているが、もう使わない。
    static readonly Def[] Defs =
    {
        new Def("wood", "S2_Mat_Wood", "木材", "乾いた板。拠点を直す材料になる。売ることもできる。", new Vector3(-25f, 35f, 0f), ItemRarity.Common, 20),
        new Def("cloth", "S2_Mat_Cloth", "布", "巻いた麻の布。拠点を直す材料になる。売ることもできる。", new Vector3(-25f, 35f, 0f), ItemRarity.Common, 20),
        new Def("screw", "S2_Mat_Screw", "ネジ", "真鍮のネジ。拠点を直す材料になる。売ることもできる。", new Vector3(-25f, 35f, 0f), ItemRarity.Common, 15),
        new Def("iron", "S2_Mat_Iron", "鉄", "鉄の延べ棒。拠点を直す材料になる。売ることもできる。", new Vector3(-25f, 35f, 0f), ItemRarity.Common, 30),
        new Def("gear", "S2_Mat_Gear", "歯車", "塔の仕掛けから外れた歯車。細かい細工に要る。高く売れる。", new Vector3(-65f, 25f, 0f), ItemRarity.Uncommon, 80),
        new Def("fine_cloth", "S2_Mat_FineCloth", "上質な布", "金の糸で縁を取った深い色の布。大事な物を直すのに要る。高く売れる。", new Vector3(-25f, 35f, 0f), ItemRarity.Rare, 150),
    };

    const string PartsRoot = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Sanctum2";
    const string ArtFolder = "Assets/_Project/RogueAI/Items/Art/SanctumMaterials";
    const string SrcDrop = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_Knuckle.prefab";
    const string SrcIcon = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_Knuckle.prefab";
    const string SrcItem = "Assets/_Project/RogueAI/Items/Data/Item_Pebble.asset";

    public static float DropSize = 0.7f;    // 落ちている時の大きさ（いちばん長い辺・m）
    public static float IconSize = 0.7f;    // アイコン用の模型の大きさ
    public static int MaxStack = 20;

    [MenuItem("DIMAZE/Items/Build Sanctum Materials")]
    public static void BuildAll()
    {
        EnsureFolder(ArtFolder);
        BuildMaterialModels();
        foreach (var d in Defs)
        {
            GameObject part = FindPart(d.prefabName);
            if (part == null) { Debug.LogError("[SanctumMaterial] 部品が無い: " + d.prefabName); continue; }
            string dropPath = "Assets/_Project/RogueAI/Items/Prefabs/DropItems/DropItem_Sanctum_" + d.id + ".prefab";
            string iconPath = "Assets/_Project/RogueAI/Items/Prefabs/Icons/Icon_Sanctum_" + d.id + ".prefab";
            string itemPath = "Assets/_Project/RogueAI/Items/Resources/ItemDataExtra/Item_Sanctum_" + d.id + ".asset";
            string pngPath = ArtFolder + "/Sanctum_" + d.id + "_Icon.png";
            CopyIfMissing(SrcDrop, dropPath);
            CopyIfMissing(SrcIcon, iconPath);
            CopyIfMissing(SrcItem, itemPath);
            AssetDatabase.SaveAssets();
            var item = AssetDatabase.LoadAssetAtPath<ItemData>(itemPath);

            ReplaceVisual(dropPath, part, DropSize, Quaternion.identity, "DropItem_Sanctum_" + d.id, w =>
            {
                var so = new SerializedObject(w);
                so.FindProperty("itemId").stringValue = d.id;
                so.FindProperty("itemData").objectReferenceValue = item;
                so.ApplyModifiedPropertiesWithoutUndo();
            });
            ReplaceVisual(iconPath, part, IconSize, Quaternion.Euler(d.iconEuler), "Icon_Sanctum_" + d.id, null);
            Sprite icon = BakeIcon(part, Quaternion.Euler(d.iconEuler), pngPath);

            item.itemId = d.id;
            item.displayName = d.nameJa;
            item.description = d.descJa;
            item.itemCategory = ItemCategory.None;
            item.rarityDisplayNames = new string[0];
            item.iconPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(iconPath);
            item.icon = icon;
            item.maxStack = MaxStack;
            item.rarity = d.rarity;
            item.baseSellPrice = d.sell;
            item.baseBuyPrice = 0;
            var iso = new SerializedObject(item);
            iso.FindProperty("worldDropPrefab").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(dropPath);
            iso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(item);
            Debug.Log("[SanctumMaterial] 作った: " + d.id + " ← " + d.prefabName);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    // ───────────────────────── 設備の段階（見た目・費用・効果）

    sealed class StageSpec
    {
        public string[] add;                       // この段階で足される家具（完成形のプレハブの子の名前）
        public int gold;
        public (string id, int count)[] mats;
        public (string stat, float amount)[] fx;
        public string desc;
    }

    const string AssemblyDir = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade/Sanctum2/Assemblies/";

    /// <summary>
    /// 寝床・売り台の段階を作り直す（2026-11-17。本人「もっと段階多くしない？お金ももっと高く。1 層クリアするだけで 1000 は稼げる」）。
    /// 段階ごとに家具が 1〜2 個ずつ足されていく。足される家具が、そのまま要る部品になる。
    /// 見た目は、完成形（Bed_Stage3 / Shop_Stage3）から、まだ足していない家具を抜いて作る（置き場所がずれない）。
    /// 数字を変える時は、ここを直してメニューから流し直す。
    /// </summary>
    [MenuItem("DIMAZE/拠点/寝床と売り台の段階を流し込む")]
    public static void ApplyStationCosts()
    {
        const string heal = "rest_heal_ratio", lineup = "shop_lineup";
        // 寝床: 藁 30% から、段階ごとに +5%。いまは 4 段階で 50% まで（本人 2026-11-17「今は 4 段までにして、50% とかに。呪いもまだ実装してない。アプデで増やしていこう」）。
        // 5 段階目からは先の分。出す時は StagesNow を増やす（効果の数字と、呪いを解く効果をどこに付けるかは、その時に決め直す）
        // 素材は 木材・布・ネジ・鉄（ふつう）／歯車（めずらしい）／上質な布（レア）。大事な段階にだけレアを混ぜる
        BuildStation("bed", "Bed_Stage3", "Bed_Step", new[]
        {
            new StageSpec { add = new[] { "S2_BedFrame", "S2_Mattress" }, gold = 0,    mats = new[] { ("wood", 2), ("cloth", 1) },       fx = new[] { (heal, 0.05f) }, desc = "木の寝台。体力が 35% 戻る" },
            new StageSpec { add = new[] { "S2_Pillow" },                  gold = 400,  mats = new[] { ("cloth", 2) },                     fx = new[] { (heal, 0.05f) }, desc = "枕。体力が 40% 戻る" },
            new StageSpec { add = new[] { "S2_Blanket" },                 gold = 800,  mats = new[] { ("cloth", 3) },                     fx = new[] { (heal, 0.05f) }, desc = "毛布。体力が 45% 戻る" },
            new StageSpec { add = new[] { "S2_FurThrow" },                gold = 1200, mats = new[] { ("cloth", 2), ("fine_cloth", 1) },  fx = new[] { (heal, 0.05f) }, desc = "毛皮。体力が 50% 戻る" },
            new StageSpec { add = new[] { "S2_CanopyFrame" },             gold = 1800, mats = new[] { ("wood", 6), ("screw", 4) },        fx = new[] { (heal, 0.05f) }, desc = "天蓋の枠。体力が 55% 戻る" },
            new StageSpec { add = new[] { "S2_Curtain" },                 gold = 2400, mats = new[] { ("cloth", 4), ("fine_cloth", 2) },  fx = new[] { (heal, 0.05f) }, desc = "天蓋の幕。体力が 60% 戻る" },
            new StageSpec { add = new[] { "S2_Rug", "S2_Candelabra" },    gold = 3000, mats = new[] { ("fine_cloth", 3), ("iron", 2) },   fx = new[] { (heal, 0.05f) }, desc = "敷物と燭台。体力が 65% 戻る" },
        }, StagesNow);
        // 売り台: 並ぶ品が 4 つから、段階ごとに +1（いまは 4 段階で 8 つ）
        BuildStation("shop", "Shop_Stage3", "Shop_Step", new[]
        {
            new StageSpec { add = new[] { "S2_Counter", "S2_Crate#1", "S2_Barrel", "S2_Awning" }, gold = 600,  mats = new[] { ("wood", 2), ("cloth", 2) },      fx = new[] { (lineup, 1f) }, desc = "日よけ。並ぶ品が 5 つになる" },
            new StageSpec { add = new[] { "S2_Lantern" },                                         gold = 1200, mats = new[] { ("iron", 2), ("screw", 2) },      fx = new[] { (lineup, 1f) }, desc = "ランタン。並ぶ品が 6 つになる" },
            new StageSpec { add = new[] { "S2_Shelf", "S2_Potions" },                             gold = 2000, mats = new[] { ("wood", 4), ("screw", 3) },      fx = new[] { (lineup, 1f) }, desc = "飾り棚。並ぶ品が 7 つになる" },
            new StageSpec { add = new[] { "S2_Scale", "S2_Scrolls", "S2_Crate#2" },               gold = 3000, mats = new[] { ("iron", 3), ("gear", 1) },       fx = new[] { (lineup, 1f) }, desc = "天秤。並ぶ品が 8 つになる" },
            new StageSpec { add = new[] { "S2_Banner", "S2_Books", "S2_CoinPouch", "S2_Urn" },    gold = 4000, mats = new[] { ("fine_cloth", 2), ("gear", 2) }, fx = new[] { (lineup, 1f) }, desc = "旗と帳簿。並ぶ品が 9 つになる" },
        }, StagesNow);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    /// <summary>いま遊べる段階の数。表にはその先も書いてある。アプデで増やす時は、ここを増やして流し直す。</summary>
    const int StagesNow = 4;

    static void BuildStation(string stationId, string fullLookName, string stepPrefix, StageSpec[] allSpecs, int count)
    {
        var specs = new StageSpec[Mathf.Min(count, allSpecs.Length)];
        System.Array.Copy(allSpecs, specs, specs.Length);
        var def = AssetDatabase.LoadAssetAtPath<SanctumStationDefinition>("Assets/_Project/RogueAI/Resources/Sanctum/Stations/Station_" + stationId + ".asset");
        if (def == null || def.stages == null || def.stages.Length == 0) { Debug.LogError("[SanctumMaterial] 設備が無い: " + stationId); return; }

        var stages = new SanctumStationDefinition.Stage[specs.Length + 1];
        stages[0] = def.stages[0];   // 段階 0（壊れている姿）はそのまま
        var keep = new System.Collections.Generic.List<string>();
        for (int i = 0; i < specs.Length; i++)
        {
            StageSpec sp = specs[i];
            keep.AddRange(sp.add);
            var st = new SanctumStationDefinition.Stage
            {
                lookPrefab = MakeLook(fullLookName, stepPrefix + (i + 1), keep),
                goldCost = sp.gold,
                shardCost = 0,
                description = sp.desc,
            };
            st.materials = new SanctumStationDefinition.MaterialCost[sp.mats.Length];
            for (int m = 0; m < sp.mats.Length; m++)
            {
                string prefabName = null;
                foreach (var d in Defs) if (d.id == sp.mats[m].id) prefabName = d.prefabName;
                st.materials[m] = new SanctumStationDefinition.MaterialCost { id = sp.mats[m].id, count = sp.mats[m].count, iconPrefab = prefabName != null ? FindPart(prefabName) : null };
            }
            st.effects = new SanctumStationDefinition.Effect[sp.fx.Length];
            for (int f = 0; f < sp.fx.Length; f++)
                st.effects[f] = new SanctumStationDefinition.Effect { statId = sp.fx[f].stat, amount = sp.fx[f].amount };
            stages[i + 1] = st;
        }
        def.stages = stages;
        EditorUtility.SetDirty(def);
        Debug.Log("[SanctumMaterial] " + stationId + ": " + specs.Length + " 段階を流し込んだ");
    }

    /// <summary>
    /// 完成形のプレハブを写して、keep に無い家具を抜く。"S2_Crate#2" は「S2_Crate の 2 個目」。番号なしは全部。
    /// </summary>
    static GameObject MakeLook(string fullLookName, string outName, System.Collections.Generic.List<string> keep)
    {
        string src = AssemblyDir + fullLookName + ".prefab";
        string dst = AssemblyDir + outName + ".prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(src);
        try
        {
            var seen = new System.Collections.Generic.Dictionary<string, int>();
            for (int i = 0; i < root.transform.childCount; i++)
            {
                Transform c = root.transform.GetChild(i);
                string baseName = c.name.Split(' ')[0].Split('(')[0];
                seen.TryGetValue(baseName, out int n); n++; seen[baseName] = n;
                bool ok = keep.Contains(baseName) || keep.Contains(baseName + "#" + n);
                // 番号付きで指定された家具は、番号なしの指定では残さない
                if (ok && !keep.Contains(baseName + "#" + n) && keep.Exists(k => k.StartsWith(baseName + "#"))) ok = false;
                c.gameObject.SetActive(ok);
            }
            for (int i = root.transform.childCount - 1; i >= 0; i--)
                if (!root.transform.GetChild(i).gameObject.activeSelf) Object.DestroyImmediate(root.transform.GetChild(i).gameObject);
            root.name = outName;
            PrefabUtility.SaveAsPrefabAsset(root, dst);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return AssetDatabase.LoadAssetAtPath<GameObject>(dst);
    }

    // ───────────────────────── 素材の形（Unity の基本の形から組む）

    const string MatModelDir = PartsRoot + "/Materials";

    static Material MatColor(string name, Color color, float metallic, float smooth)
    {
        string path = MatModelDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
        m.SetColor("_BaseColor", color); m.SetFloat("_Metallic", metallic); m.SetFloat("_Smoothness", smooth);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Transform Prim(Transform parent, string name, Mesh mesh, Material mat, Vector3 pos, Vector3 euler, Vector3 scale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos; go.transform.localRotation = Quaternion.Euler(euler); go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return go.transform;
    }

    static void SaveModel(GameObject root, string name)
    {
        PrefabUtility.SaveAsPrefabAsset(root, MatModelDir + "/" + name + ".prefab");
        Object.DestroyImmediate(root);
    }

    /// <summary>歯車の形（歯の付いた円盤。真ん中に穴は開けず、色の違う軸を別に置く）。</summary>
    static Mesh GearMesh()
    {
        string path = MatModelDir + "/GearMesh.asset";
        const int teeth = 10; const float rIn = 0.36f, rOut = 0.5f, half = 0.07f;
        int n = teeth * 4;
        var ring = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            // 歯 1 つを 4 点で: 谷・山・山・谷
            int k = i % 4; float tooth = (i / 4) * Mathf.PI * 2f / teeth; float step = Mathf.PI * 2f / teeth;
            float ang = tooth + step * (k == 0 ? 0.08f : k == 1 ? 0.2f : k == 2 ? 0.5f : 0.62f);
            float r = (k == 1 || k == 2) ? rOut : rIn;
            ring[i] = new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r);
        }
        var v = new System.Collections.Generic.List<Vector3>(); var tri = new System.Collections.Generic.List<int>();
        // 上と下の面（真ん中から扇に張る）
        for (int side = 0; side < 2; side++)
        {
            float y = side == 0 ? half : -half; int c = v.Count; v.Add(new Vector3(0f, y, 0f));
            for (int i = 0; i < n; i++) v.Add(new Vector3(ring[i].x, y, ring[i].y));
            for (int i = 0; i < n; i++)
            {
                int a0 = c + 1 + i, b0 = c + 1 + (i + 1) % n;
                if (side == 0) { tri.Add(c); tri.Add(b0); tri.Add(a0); } else { tri.Add(c); tri.Add(a0); tri.Add(b0); }
            }
        }
        // ふち（面ごとに点を分けて、角を立てる）
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = ring[i], p1 = ring[(i + 1) % n]; int c = v.Count;
            v.Add(new Vector3(p0.x, half, p0.y)); v.Add(new Vector3(p1.x, half, p1.y)); v.Add(new Vector3(p1.x, -half, p1.y)); v.Add(new Vector3(p0.x, -half, p0.y));
            tri.Add(c); tri.Add(c + 1); tri.Add(c + 2); tri.Add(c); tri.Add(c + 2); tri.Add(c + 3);
        }
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh == null) { mesh = new Mesh { name = "GearMesh" }; AssetDatabase.CreateAsset(mesh, path); }
        mesh.Clear(); mesh.SetVertices(v); mesh.SetTriangles(tri, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    /// <summary>木材・布・ネジ・鉄・歯車・上質な布の形を作る（作り直す）。大きさは実物くらい（m）。</summary>
    public static void BuildMaterialModels()
    {
        EnsureFolder(MatModelDir);
        Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        Mesh cyl = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
        Material wood1 = AssetDatabase.LoadAssetAtPath<Material>(AssemblyDir + "M_StorageBoxWood1.mat");
        Material wood2 = AssetDatabase.LoadAssetAtPath<Material>(AssemblyDir + "M_StorageBoxWood2.mat");
        Material wood3 = AssetDatabase.LoadAssetAtPath<Material>(AssemblyDir + "M_StorageBoxWood3.mat");
        Material linen = MatColor("M_Mat_Linen", new Color(0.78f, 0.70f, 0.55f), 0f, 0.15f);
        Material linenDark = MatColor("M_Mat_LinenDark", new Color(0.55f, 0.47f, 0.34f), 0f, 0.1f);
        Material cord = MatColor("M_Mat_Cord", new Color(0.35f, 0.22f, 0.12f), 0f, 0.1f);
        Material iron = MatColor("M_Mat_Iron", new Color(0.36f, 0.38f, 0.42f), 0.85f, 0.45f);
        Material brass = MatColor("M_Mat_Brass", new Color(0.80f, 0.60f, 0.25f), 0.9f, 0.55f);
        Material brassDark = MatColor("M_Mat_BrassDark", new Color(0.42f, 0.30f, 0.14f), 0.8f, 0.4f);
        Material fine = MatColor("M_Mat_FineCloth", new Color(0.36f, 0.12f, 0.45f), 0f, 0.35f);
        Material gold = MatColor("M_Mat_Gold", new Color(0.95f, 0.75f, 0.25f), 0.9f, 0.6f);
        AssetDatabase.SaveAssets();

        // 木材: 板を 3 枚、少しずらして重ねる
        var wood = new GameObject("S2_Mat_Wood");
        Prim(wood.transform, "Plank1", cube, wood1, new Vector3(0f, 0.04f, 0.06f), new Vector3(0f, 4f, 0f), new Vector3(0.95f, 0.08f, 0.2f));
        Prim(wood.transform, "Plank2", cube, wood2, new Vector3(0.03f, 0.04f, -0.16f), new Vector3(0f, -5f, 0f), new Vector3(0.9f, 0.08f, 0.2f));
        Prim(wood.transform, "Plank3", cube, wood3, new Vector3(-0.02f, 0.12f, -0.04f), new Vector3(0f, 12f, 0f), new Vector3(0.92f, 0.08f, 0.2f));
        SaveModel(wood, "S2_Mat_Wood");

        // 布: 巻いた反物と、ほどけた端。ひもで縛る
        System.Action<string, Material, Material, Material> bolt = (name, body, inner, tie) =>
        {
            var g = new GameObject(name);
            Prim(g.transform, "Roll", cyl, body, new Vector3(0f, 0.16f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.32f, 0.36f, 0.32f));
            Prim(g.transform, "Core", cyl, inner, new Vector3(0f, 0.16f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.12f, 0.37f, 0.12f));
            Prim(g.transform, "Flap", cube, body, new Vector3(0f, 0.015f, 0.22f), Vector3.zero, new Vector3(0.7f, 0.03f, 0.3f));
            Prim(g.transform, "Tie1", cyl, tie, new Vector3(-0.2f, 0.16f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.335f, 0.02f, 0.335f));
            Prim(g.transform, "Tie2", cyl, tie, new Vector3(0.2f, 0.16f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.335f, 0.02f, 0.335f));
            SaveModel(g, name);
        };
        bolt("S2_Mat_Cloth", linen, linenDark, cord);
        bolt("S2_Mat_FineCloth", fine, gold, gold);

        // 鉄: 延べ棒を 3 本、山に積む
        var ig = new GameObject("S2_Mat_Iron");
        Prim(ig.transform, "Ingot1", cube, iron, new Vector3(0f, 0.06f, 0.11f), new Vector3(0f, 3f, 0f), new Vector3(0.5f, 0.12f, 0.2f));
        Prim(ig.transform, "Ingot2", cube, iron, new Vector3(0f, 0.06f, -0.11f), new Vector3(0f, -4f, 0f), new Vector3(0.5f, 0.12f, 0.2f));
        Prim(ig.transform, "Ingot3", cube, iron, new Vector3(0f, 0.18f, 0f), new Vector3(0f, 8f, 0f), new Vector3(0.46f, 0.12f, 0.18f));
        SaveModel(ig, "S2_Mat_Iron");

        // ネジ: 頭の付いた軸を 3 本
        var sc = new GameObject("S2_Mat_Screw");
        System.Action<string, Vector3, Vector3> screw = (name, pos, euler) =>
        {
            var s = new GameObject(name).transform; s.SetParent(sc.transform, false); s.localPosition = pos; s.localRotation = Quaternion.Euler(euler);
            Prim(s, "Shaft", cyl, brass, new Vector3(0f, 0.16f, 0f), Vector3.zero, new Vector3(0.07f, 0.16f, 0.07f));
            Prim(s, "Head", cyl, brass, new Vector3(0f, 0.34f, 0f), Vector3.zero, new Vector3(0.18f, 0.025f, 0.18f));
            Prim(s, "Slot", cube, brassDark, new Vector3(0f, 0.366f, 0f), Vector3.zero, new Vector3(0.16f, 0.012f, 0.03f));
            for (int k = 0; k < 4; k++)
                Prim(s, "Thread" + k, cyl, brassDark, new Vector3(0f, 0.05f + k * 0.06f, 0f), new Vector3(8f, 0f, 0f), new Vector3(0.085f, 0.008f, 0.085f));
        };
        screw("Screw1", new Vector3(-0.16f, 0f, 0f), Vector3.zero);
        screw("Screw2", new Vector3(0.1f, 0.045f, 0.12f), new Vector3(90f, 30f, 0f));
        screw("Screw3", new Vector3(0.22f, 0.045f, -0.2f), new Vector3(90f, -70f, 0f));
        SaveModel(sc, "S2_Mat_Screw");

        // 歯車: 大きい歯車と小さい歯車。立てかけて見せる
        Mesh gearMesh = GearMesh();
        var gr = new GameObject("S2_Mat_Gear");
        Prim(gr.transform, "GearBig", gearMesh, brass, new Vector3(0f, 0.07f, 0f), Vector3.zero, Vector3.one * 0.6f);
        Prim(gr.transform, "HubBig", cyl, brassDark, new Vector3(0f, 0.07f, 0f), Vector3.zero, new Vector3(0.16f, 0.06f, 0.16f));
        Prim(gr.transform, "GearSmall", gearMesh, brassDark, new Vector3(0.2f, 0.16f, 0.14f), new Vector3(-28f, 0f, 18f), Vector3.one * 0.36f);
        Prim(gr.transform, "HubSmall", cyl, brass, new Vector3(0.2f, 0.16f, 0.14f), new Vector3(-28f, 0f, 18f), new Vector3(0.09f, 0.04f, 0.09f));
        SaveModel(gr, "S2_Mat_Gear");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    static GameObject FindPart(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets(name + " t:Prefab", new[] { PartsRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == name)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        return null;
    }

    /// <summary>写してきたプレハブの Visual の形を空にして、部品を小さくして中に入れる。</summary>
    static void ReplaceVisual(string prefabPath, GameObject part, float size, Quaternion rot, string rootName, System.Action<WorldDroppedItem> setup)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            Transform vis = root.transform.Find("Visual");
            if (vis != null)
            {
                var mf = vis.GetComponent<MeshFilter>(); if (mf != null) mf.sharedMesh = null;
                var mr = vis.GetComponent<MeshRenderer>(); if (mr != null) mr.enabled = false;
                foreach (var fx in vis.GetComponentsInChildren<ClawGauntletFx>(true)) Object.DestroyImmediate(fx);
                for (int i = vis.childCount - 1; i >= 0; i--) Object.DestroyImmediate(vis.GetChild(i).gameObject);
                vis.localPosition = Vector3.zero; vis.localRotation = Quaternion.identity; vis.localScale = Vector3.one;

                var holder = new GameObject("Part").transform;
                holder.SetParent(vis, false);
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(part, holder);
                inst.transform.localPosition = Vector3.zero; inst.transform.localRotation = Quaternion.identity;
                foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                Bounds b = WorldBounds(inst);
                float max = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                float s = max > 1e-4f ? size / max : 1f;
                // 底の真ん中を原点に合わせてから縮める
                inst.transform.position -= new Vector3(b.center.x, b.min.y, b.center.z) - holder.position;
                holder.localScale = Vector3.one * s;
                holder.localRotation = rot;
            }
            if (setup != null)
            {
                var w = root.GetComponentInChildren<WorldDroppedItem>(true);
                if (w != null) setup(w);
            }
            root.name = rootName;
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static Bounds WorldBounds(GameObject go)
    {
        bool any = false; Bounds b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return b;
    }

    static Sprite BakeIcon(GameObject part, Quaternion rot, string pngPath)
    {
        const int size = 256;
        var scene = EditorSceneManager.NewPreviewScene();
        var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
        try
        {
            var pivot = new GameObject("Pivot");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(pivot, scene);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(part, scene);
            Bounds b0 = WorldBounds(go);
            go.transform.position -= b0.center;
            go.transform.SetParent(pivot.transform, true);
            pivot.transform.rotation = rot;
            var lg = new GameObject("Light");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lg, scene);
            var light = lg.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.8f;
            lg.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            var cg = new GameObject("Cam");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cg, scene);
            var cam = cg.AddComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.orthographic = true;
            Bounds b = WorldBounds(go);
            cam.orthographicSize = Mathf.Max(b.extents.x, b.extents.y) * 1.1f;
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
            System.IO.File.WriteAllBytes(pngPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(rt);
        }
        AssetDatabase.ImportAsset(pngPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(pngPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(pngPath);
    }

    static void CopyIfMissing(string src, string dst)
    {
        if (AssetDatabase.LoadMainAssetAtPath(dst) != null) return;
        EnsureFolder(System.IO.Path.GetDirectoryName(dst).Replace('\\', '/'));
        if (!AssetDatabase.CopyAsset(src, dst)) Debug.LogError($"[SanctumMaterial] 写せなかった: {src} → {dst}");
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
