#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 広げた拠点（SanctumTower_Wide.prefab）の「始まりの部屋」を部品から組み直す（2026-11-17）。
/// 本人「新しいほうが狭すぎるのと、ゲートがないから次の層に進めない」「他のゲームと比較してひたすら直して」。
///
/// 形: 東西南北の辺 4m（アーチ 1 枚）・斜めの辺 8m（壁 2 枚）の八角形。内のりは東西南北 15.3m・斜め 13.7m。
/// 壁の部品は「置いた点から部屋の内側へ厚み 1.44m」なので、表の面が八角形の線に乗るよう外へずらして置く
/// （前の版は線の上に置いていたので、内のりが厚みの分だけ狭かった）。
/// 何度実行してもよい（Shell / Deco / Lights を作り直す。Plots・Passages・Wings は位置だけ直す）。
/// メニュー: DIMAZE/拠点/広い塔を組み直す
/// </summary>
public static class SanctumWideBuilder
{
    const string Root = "Assets/_Project/RogueAI/Environment/Dungeon/Art/Handmade";
    const string Dir = Root + "/Sanctum2/Assemblies/";
    const string PrefabPath = Dir + "SanctumTower_Wide.prefab";
    const float A = 7.66f;          // 東西南北の面までの距離
    const float WallDepth = 1.44f;  // 壁の厚み（内向き）
    const float ArchDepth = 1.05f;
    const float Tier = 3.67f;       // 壁 1 段の高さ
    const float Top = Tier * 2f;    // 壁の上端 7.34
    const float Apex = 10.6f;       // 天井のてっぺん

    static readonly Dictionary<string, GameObject> s_cache = new Dictionary<string, GameObject>();

    static GameObject P(string name)
    {
        if (s_cache.TryGetValue(name, out var g) && g != null) return g;
        foreach (var id in AssetDatabase.FindAssets(name + " t:Prefab", new[] { Root }))
        {
            var a = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(id));
            if (a != null && a.name == name) { s_cache[name] = a; return a; }
        }
        Debug.LogWarning("[SanctumWideBuilder] 部品が無い: " + name);
        return null;
    }

    static Transform Put(Transform parent, string prefab, Vector3 pos, float rotY, Vector3 scale, string rename = null)
    {
        var src = P(prefab);
        if (src == null) return null;
        var go = (GameObject)PrefabUtility.InstantiatePrefab(src, parent);
        go.name = rename ?? prefab;
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
        go.transform.localScale = scale;
        return go.transform;
    }

    static Transform Group(Transform parent, string name)
    {
        var t = parent.Find(name);
        if (t != null) Object.DestroyImmediate(t.gameObject);
        t = new GameObject(name).transform;
        t.SetParent(parent, false);
        return t;
    }

    static Light AddLight(Transform parent, string name, Vector3 pos, Color c, float range, float intensity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point; l.color = c; l.range = range; l.intensity = intensity; l.shadows = LightShadows.None;
        return l;
    }

    static T Asset<T>(string file, System.Func<T> make) where T : Object
    {
        var a = AssetDatabase.LoadAssetAtPath<T>(Dir + file);
        if (a == null) { a = make(); AssetDatabase.CreateAsset(a, Dir + file); }
        return a;
    }

    // 向き（内側を向く回転）と、その外向きの単位ベクトル
    static float InwardRot(Vector3 outward) => Mathf.Atan2(-outward.x, -outward.z) * Mathf.Rad2Deg;

    [MenuItem("DIMAZE/拠点/広い塔を組み直す")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("[SanctumWideBuilder] Play 中は組み直さない"); return; }
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            AssetDatabase.CopyAsset(Dir + "SanctumTower_Expandable.prefab", PrefabPath);

        var floorMesh = BuildFloorMesh();
        var ceilMesh = BuildCeilingMesh();
        var shaftMesh = BuildShaftMesh();
        var matVoid = Asset("M_SanctumVoid.mat", () => { var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")); m.SetColor("_BaseColor", Color.black); return m; });
        var matOculus = Asset("M_SanctumOculus.mat", () => { var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")); m.SetColor("_BaseColor", new Color(1.1f, 1.4f, 2.0f, 1f)); return m; });
        // 月の窓は真っ白に飛ばさない（見上げた時に紙の皿に見えるので、淡い青にして真鍮の枠で囲む）
        matOculus.SetColor("_BaseColor", new Color(0.5f, 0.68f, 1.0f, 1f)); EditorUtility.SetDirty(matOculus);
        var discMesh = BuildDiscMesh();
        var ocRimMesh = BuildRingMesh("OculusRim_StartWide.asset", 1.3f, 1.8f);
        var rimMesh = BuildRingMesh("SealRim_StartWide.asset", 1.60f, 1.86f);
        var ringMesh = BuildRingMesh("FloorRing_StartWide.asset", 4.55f, 4.67f);
        Material matBrass = null;
        foreach (var id in AssetDatabase.FindAssets("M_SR_Brass t:Material")) { matBrass = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(id)); if (matBrass != null) break; }
        var matSeal = Asset("M_SanctumSealBrass.mat", () => { var m = matBrass != null ? new Material(matBrass) : new Material(Shader.Find("Universal Render Pipeline/Lit")); m.SetColor("_BaseColor", new Color(0.42f, 0.33f, 0.2f, 1f)); if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.45f); return m; });
        var matDust = AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.render-pipelines.universal/Runtime/Materials/ParticlesUnlit.mat");
        var matShaft = Asset("M_SanctumMoonShaft.mat", () =>
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 2f);   // 透明・加算
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            m.SetInt("_ZWrite", 0); m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = 3000;
            m.SetColor("_BaseColor", new Color(0.55f, 0.72f, 1f, 1f));
            return m;
        });

        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var start = root.transform.Find("Start");
            // 前の版でじかに置いていた壁・柱・アーチ・明かり・小物は消す
            for (int i = start.childCount - 1; i >= 0; i--)
            {
                var c = start.GetChild(i);
                if (c.name == "S2_Wall" || c.name == "S2_Pillar" || c.name == "S2_ArchFrame" || c.name == "Light" || c.name == "Clutter")
                    Object.DestroyImmediate(c.gameObject);
            }
            var shell = Group(start, "Shell");
            var deco = Group(start, "Deco");
            var lights = Group(start, "Lights");

            // ── 壁（斜めの 4 面 × 2 枚 × 2 段）
            int[] sx = { 1, 1, -1, -1 }; int[] sz = { 1, -1, -1, 1 };
            float q1 = 2f + (A - 2f) * 0.25f, q3 = 2f + (A - 2f) * 0.75f;
            for (int f = 0; f < 4; f++)
            {
                var outward = new Vector3(sx[f], 0f, sz[f]).normalized;
                float rot = InwardRot(outward);
                var pts = new[] { new Vector3(sx[f] * q1, 0f, sz[f] * q3), new Vector3(sx[f] * q3, 0f, sz[f] * q1) };
                foreach (var p in pts)
                {
                    var at = p + outward * WallDepth;
                    Put(shell, "S2_Wall", at, rot, Vector3.one);
                    Put(shell, "S2_Wall", at + Vector3.up * Tier, rot, Vector3.one, "Upper_S2_Wall");
                    // 旗（上の段）
                    Put(deco, "S2_Banner", p - outward * 0.12f + Vector3.up * 6.7f, rot, Vector3.one);
                }
                // 面の真ん中の細い柱（壁の継ぎ目を隠す）
                var mid = new Vector3(sx[f] * (2f + A) * 0.5f, 0f, sz[f] * (2f + A) * 0.5f);
                Put(shell, "S2_Pillar", mid + outward * 0.25f, 0f, new Vector3(0.6f, 1.7f, 0.6f), "S2_Pillar_Mid");
            }
            // ── 角の柱 8 本
            float pa = A - 0.05f, pc = 2.0f;
            foreach (var v in new[] { new Vector3(pc, 0, pa), new Vector3(pa, 0, pc), new Vector3(pa, 0, -pc), new Vector3(pc, 0, -pa), new Vector3(-pc, 0, -pa), new Vector3(-pa, 0, -pc), new Vector3(-pa, 0, pc), new Vector3(-pc, 0, pa) })
                Put(shell, "S2_Pillar", v, 0f, new Vector3(1.1f, 1.7f, 1.1f));

            // ── 東西南北の面: 北・東・西は通路のアーチ（Passages 側）＋上の段の壁。南は出撃のゲートの後ろの壁
            var card = new[] { new Vector3(0, 0, 1), new Vector3(1, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, -1) };
            for (int i = 0; i < 4; i++)
            {
                var outward = card[i]; float rot = InwardRot(outward);
                var at = outward * (A + WallDepth);
                if (i == 3) Put(shell, "S2_Wall", at, rot, Vector3.one, "S2_Wall_South");
                float y0 = i == 3 ? Tier : 3.93f;
                Put(shell, "S2_Wall", at + Vector3.up * y0, rot, new Vector3(1f, (Top - y0) / Tier, 1f), "Upper_S2_Wall");
            }

            // ── 天井（八角の低い円蓋）と、てっぺんの月の窓
            var ceil = new GameObject("Ceiling"); ceil.transform.SetParent(shell, false);
            ceil.AddComponent<MeshFilter>().sharedMesh = ceilMesh;
            var floor = start.Find("Floor");
            var cmr = ceil.AddComponent<MeshRenderer>();
            cmr.sharedMaterial = floor.GetComponent<MeshRenderer>().sharedMaterial;
            cmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var oc = new GameObject("Oculus"); oc.AddComponent<MeshFilter>().sharedMesh = discMesh; oc.AddComponent<MeshRenderer>();
            oc.transform.SetParent(shell, false); oc.transform.localPosition = new Vector3(0f, Apex - 0.35f, 0f); oc.transform.localRotation = Quaternion.Euler(180f, 0f, 0f); oc.transform.localScale = Vector3.one * 1.35f;
            oc.GetComponent<MeshRenderer>().sharedMaterial = matOculus; oc.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var ocRim = new GameObject("OculusRim"); ocRim.transform.SetParent(shell, false); ocRim.transform.localPosition = new Vector3(0f, Apex - 0.38f, 0f); ocRim.transform.localRotation = Quaternion.Euler(180f, 0f, 0f);
            ocRim.AddComponent<MeshFilter>().sharedMesh = ocRimMesh; var orr = ocRim.AddComponent<MeshRenderer>(); orr.sharedMaterial = matSeal; orr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // 円蓋の梁（8 本）。のっぺりした天井に骨組みを見せる
            {
                var lo = Octagon(A + 0.4f, 2.2f, Top - 0.05f); var hi = Octagon(1.9f, 0.8f, Apex);
                for (int i = 0; i < 8; i++)
                {
                    Vector3 a = lo[i] + Vector3.down * 0.1f, b = hi[i] + Vector3.down * 0.1f;
                    var rib = GameObject.CreatePrimitive(PrimitiveType.Cube); rib.name = "VaultRib"; Object.DestroyImmediate(rib.GetComponent<Collider>());
                    rib.transform.SetParent(shell, false); rib.transform.localPosition = (a + b) * 0.5f; rib.transform.localRotation = Quaternion.LookRotation(b - a);
                    rib.transform.localScale = new Vector3(0.26f, 0.26f, (b - a).magnitude);
                    var rr = rib.GetComponent<MeshRenderer>(); rr.sharedMaterial = matSeal; rr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            var shaft = new GameObject("MoonShaft"); shaft.transform.SetParent(shell, false);
            shaft.AddComponent<MeshFilter>().sharedMesh = shaftMesh;
            var smr = shaft.AddComponent<MeshRenderer>(); smr.sharedMaterial = matShaft; smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; smr.receiveShadows = false;

            // ── 床
            floor.GetComponent<MeshFilter>().sharedMesh = floorMesh; floor.GetComponent<MeshCollider>().sharedMesh = floorMesh;

            // ── 区画（壁の表から 1.1m 手前）
            var plots = start.Find("Plots");
            // 着いた時（北寄りに立って南のゲートを向く）に、ゲート・売り台・寝床が 1 画面に入るよう、設備は南側の斜めの壁へ。
            // 他のゲームの拠点（Hades の館・Dead Cells の通路）は、出口へ歩く途中で設備が目に入る並びになっている。
            SetPos(plots, "Plot_bed", new Vector3(-5.4f, 0, -2.7f)); SetRotY(plots, "Plot_bed", 225f);   // ゲートの台座（半径 3m）から離して、壁の東西寄りへ
            SetPos(plots, "Plot_shop", new Vector3(5.4f, 0, -2.7f)); SetRotY(plots, "Plot_shop", 315f);
            SetPos(plots, "Plot_portal", Vector3.zero);
            SetPos(plots, "Plot_storage", new Vector3(-4.45f, 0, 4.45f)); SetRotY(plots, "Plot_storage", 135f);

            // ── 「触れる」の見せ方（遠くの印 ◆・近くのふちの線・足元の真鍮の縁）を売り台と寝床に付ける
            {
                var outlineShader = Shader.Find("DIMAZE/InteractOutline");
                Material matOutline = outlineShader != null ? Asset("M_InteractOutline.mat", () => new Material(outlineShader)) : null;
                var zoneRim = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Environment/Hub/Materials/M_Hub_ZoneRim.mat");
                foreach (var plotName in new[] { "Plot_bed", "Plot_shop" })
                {
                    var p = plots.Find(plotName); if (p == null) continue;
                    var aff = p.GetComponent<InteractableAffordance>(); if (aff == null) aff = p.gameObject.AddComponent<InteractableAffordance>();
                    var so = new SerializedObject(aff); so.FindProperty("outlineMaterial").objectReferenceValue = matOutline; so.ApplyModifiedPropertiesWithoutUndo();
                    var ff = p.GetComponent<WorldInteractableFloorFrame>(); if (ff == null) ff = p.gameObject.AddComponent<WorldInteractableFloorFrame>();
                    var sf = new SerializedObject(ff); sf.FindProperty("rimMaterial").objectReferenceValue = zoneRim; sf.ApplyModifiedPropertiesWithoutUndo();

                    // その場で直す（「直す: ○○」）と、次に要る物を上に浮かべる表示
                    var spotT = p.Find("RestoreSpot");
                    if (spotT == null) { spotT = new GameObject("RestoreSpot").transform; spotT.SetParent(p, false); }
                    var plotBox = p.GetComponent<BoxCollider>();
                    var spotBox = spotT.GetComponent<BoxCollider>(); if (spotBox == null) spotBox = spotT.gameObject.AddComponent<BoxCollider>();
                    spotBox.isTrigger = true; if (plotBox != null) { spotBox.center = plotBox.center; spotBox.size = plotBox.size; }
                    if (spotT.GetComponent<SanctumRestoreSpot>() == null) spotT.gameObject.AddComponent<SanctumRestoreSpot>();
                    if (p.GetComponent<SanctumCostDisplay>() == null) p.gameObject.AddComponent<SanctumCostDisplay>();
                }

                // ── 店番のいない売り台: 壁の穴（塔の仕掛け）から品が落ちてきて並ぶ。品に触って買う
                {
                    var shopPlot = plots.Find("Plot_shop");
                    if (shopPlot != null)
                    {
                        var oldChute = shopPlot.Find("ShopChute"); if (oldChute != null) Object.DestroyImmediate(oldChute.gameObject);
                        var chuteT = new GameObject("ShopChute").transform; chuteT.SetParent(shopPlot, false);
                        chuteT.localPosition = new Vector3(0f, 3.25f, -1.02f); chuteT.localRotation = Quaternion.Euler(90f, 0f, 0f);
                        var hole = new GameObject("Hole"); hole.transform.SetParent(chuteT, false); hole.transform.localScale = Vector3.one * 0.62f;
                        hole.AddComponent<MeshFilter>().sharedMesh = discMesh; var holeR = hole.AddComponent<MeshRenderer>(); holeR.sharedMaterial = matVoid; holeR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        var chuteRim = new GameObject("Rim"); chuteRim.transform.SetParent(chuteT, false); chuteRim.transform.localPosition = new Vector3(0f, 0.01f, 0f); chuteRim.transform.localScale = Vector3.one * 0.5f;
                        chuteRim.AddComponent<MeshFilter>().sharedMesh = ocRimMesh; var chuteRimR = chuteRim.AddComponent<MeshRenderer>(); chuteRimR.sharedMaterial = matSeal; chuteRimR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                        var disp = shopPlot.GetComponent<SanctumShopDisplay>(); if (disp == null) disp = shopPlot.gameObject.AddComponent<SanctumShopDisplay>();
                        var dso = new SerializedObject(disp);
                        dso.FindProperty("chute").objectReferenceValue = chuteT;
                        dso.FindProperty("outlineMaterial").objectReferenceValue = matOutline;
                        dso.FindProperty("baseSlots").intValue = 4;  // 直す前から 4 つ並ぶ（本人 2026-11-17「売り台は最初は 4 個でいい」）
                        dso.FindProperty("maxSlots").intValue = 9;
                        dso.ApplyModifiedPropertiesWithoutUndo();

                        // 売り台の印やキー表示の高さに、壁の穴を数えない
                        var shopAff = shopPlot.GetComponent<InteractableAffordance>();
                        if (shopAff != null)
                        {
                            var aso = new SerializedObject(shopAff);
                            var ign = aso.FindProperty("ignoreRoots"); ign.arraySize = 1; ign.GetArrayElementAtIndex(0).objectReferenceValue = chuteT;
                            aso.ApplyModifiedPropertiesWithoutUndo();
                        }
                    }
                }

                // ── チェスト（素材をしまう倉庫）。最初から置いてある古い箱。区画 plot_storage に置く
                {
                    var storagePlot = plots.Find("Plot_storage");
                    if (storagePlot != null)
                    {
                        var oldLook = storagePlot.Find("ChestLook"); if (oldLook != null) Object.DestroyImmediate(oldLook.gameObject);
                        // 板を組んだ、ただの木の箱（本人 2026-11-17 がパルワールドの木の箱の絵を見せて「これだったらただの箱に見える」）。
                        // 宝箱の形（丸いふた・金具・宝石）を使わない。板・角の柱・すじかい・平らなふた、だけで組む。ふたは奥の辺を軸に開く。
                        Transform chestHinge = BuildStorageBox(storagePlot);
                        var chestBox = storagePlot.GetComponent<BoxCollider>(); if (chestBox == null) chestBox = storagePlot.gameObject.AddComponent<BoxCollider>();
                        chestBox.isTrigger = true; chestBox.center = new Vector3(0f, 1f, 0.9f); chestBox.size = new Vector3(2.6f, 2f, 2.6f);
                        var chestComp = storagePlot.GetComponent<SanctumStorageChest>(); if (chestComp == null) chestComp = storagePlot.gameObject.AddComponent<SanctumStorageChest>();
                        var chestCompSo = new SerializedObject(chestComp); chestCompSo.FindProperty("lidAnimator").objectReferenceValue = null; chestCompSo.FindProperty("lidHinge").objectReferenceValue = chestHinge; chestCompSo.ApplyModifiedPropertiesWithoutUndo();
                        var chestAff = storagePlot.GetComponent<InteractableAffordance>(); if (chestAff == null) chestAff = storagePlot.gameObject.AddComponent<InteractableAffordance>();
                        var cso = new SerializedObject(chestAff); cso.FindProperty("outlineMaterial").objectReferenceValue = matOutline; cso.ApplyModifiedPropertiesWithoutUndo();
                        var chestFrame = storagePlot.GetComponent<WorldInteractableFloorFrame>(); if (chestFrame == null) chestFrame = storagePlot.gameObject.AddComponent<WorldInteractableFloorFrame>();
                        var cfo = new SerializedObject(chestFrame); cfo.FindProperty("rimMaterial").objectReferenceValue = zoneRim; cfo.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                // ── 最初に部屋に落ちている「寝床を直す物」。拾って、寝床の前で直す所から始まる
                var oldSalvage = start.Find("Salvage"); if (oldSalvage != null) Object.DestroyImmediate(oldSalvage.gameObject);
                var salvage = new GameObject("Salvage").transform; salvage.SetParent(start, false);
                var picks = new[]
                {
                    // 2026-11-17 本人「木とかネジ、歯車、布、鉄とかにしたい」→ 落ちているのも素材（木材 2・布 1）
                    new { prefab = "S2_Mat_Wood", id = "wood", pickup = "start_wood", amount = 2, pos = new Vector3(3.3f, 0f, 3.9f), rot = 40f },
                    new { prefab = "S2_Mat_Cloth", id = "cloth", pickup = "start_cloth", amount = 1, pos = new Vector3(-5.5f, 0f, 1.1f), rot = 75f },
                };
                foreach (var pk in picks)
                {
                    var salv = Put(salvage, pk.prefab, pk.pos, pk.rot, Vector3.one * 1.5f, "Salvage_" + pk.id);
                    if (salv == null) continue;
                    var salvBox = salv.GetComponent<BoxCollider>(); if (salvBox == null) salvBox = salv.gameObject.AddComponent<BoxCollider>();
                    salvBox.isTrigger = true; salvBox.center = new Vector3(0f, 0.6f, 0f); salvBox.size = new Vector3(1.9f, 1.2f, 1.9f);   // 1.5 倍に広がるので、区域は約 2.8m
                    var pu = salv.gameObject.AddComponent<SanctumMaterialPickup>(); pu.materialId = pk.id; pu.pickupId = pk.pickup; pu.amount = pk.amount;
                    var salvAff = salv.gameObject.AddComponent<InteractableAffordance>();
                    var salvSo = new SerializedObject(salvAff); salvSo.FindProperty("outlineMaterial").objectReferenceValue = matOutline; salvSo.ApplyModifiedPropertiesWithoutUndo();
                }

                // ── 寝床の最初の修繕（藁 → 寝台）は、部屋で拾った枠とマットだけで直せる（お金・かけらは要らない）
                var bedDef = AssetDatabase.LoadAssetAtPath<SanctumStationDefinition>("Assets/_Project/RogueAI/Resources/Sanctum/Stations/Station_bed.asset");
                if (bedDef != null && bedDef.stages != null && bedDef.stages.Length > 1)
                {
                    var bedStage1 = bedDef.stages[1];
                    bedStage1.goldCost = 0; bedStage1.shardCost = 0;
                    bedStage1.materials = new[]
                    {
                        new SanctumStationDefinition.MaterialCost { id = "wood", count = 2, iconPrefab = P("S2_Mat_Wood") },
                        new SanctumStationDefinition.MaterialCost { id = "cloth", count = 1, iconPrefab = P("S2_Mat_Cloth") },
                    };
                    EditorUtility.SetDirty(bedDef);
                }
            }

            // ── 真ん中: 絨毯と燭台 4 本
            Put(deco, "S2_Rug", Vector3.zero, 0f, Vector3.one * 1.5f);
            // 絨毯のふち（画像の外の白い所）を真鍮の輪で縁取る＝封印の輪
            var rim = new GameObject("SealRim"); rim.transform.SetParent(deco, false); rim.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            rim.AddComponent<MeshFilter>().sharedMesh = rimMesh; var rmr = rim.AddComponent<MeshRenderer>(); rmr.sharedMaterial = matSeal;
            // 床の大きな輪（部屋の真ん中へ目を集める・燭台の外側）
            var ring2 = new GameObject("FloorRing"); ring2.transform.SetParent(deco, false); ring2.transform.localPosition = new Vector3(0f, 0.015f, 0f);
            ring2.AddComponent<MeshFilter>().sharedMesh = ringMesh; ring2.AddComponent<MeshRenderer>().sharedMaterial = rmr.sharedMaterial;
            // 真ん中に浮かぶ結晶（封印の芯）。月の光の筋の中でゆっくり回る
            var core = Put(deco, "Anchor_Crystal", new Vector3(0f, 4.9f, 0f), 0f, Vector3.one * 1.4f, "SealCore");
            if (core != null)
            {
                foreach (var c in core.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var mb in core.GetComponentsInChildren<MonoBehaviour>(true)) if (mb != null) Object.DestroyImmediate(mb);
                core.gameObject.AddComponent<SanctumFloat>();
                AddLight(lights, "Light_SealCore", new Vector3(0f, 4.6f, 0f), new Color(0.62f, 0.55f, 1f), 6f, 3f);
            }
            // 光の筋の中を漂うほこり
            var dust = new GameObject("DustMotes"); dust.transform.SetParent(deco, false); dust.transform.localPosition = new Vector3(0f, 4.2f, 0f);
            var psys = dust.AddComponent<ParticleSystem>();
            var main = psys.main; main.loop = true; main.prewarm = true; main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 11f); main.startSpeed = 0.03f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.06f); main.startColor = new Color(0.75f, 0.85f, 1f, 0.55f); main.maxParticles = 160; main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = psys.emission; em.rateOverTime = 14f;
            var sh = psys.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(4.2f, 7.5f, 4.2f);
            var vel = psys.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World; vel.x = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f); vel.y = new ParticleSystem.MinMaxCurve(-0.06f, -0.01f); vel.z = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);
            var noise = psys.noise; noise.enabled = true; noise.strength = 0.06f; noise.frequency = 0.3f;
            var colL = psys.colorOverLifetime; colL.enabled = true;
            var grad = new Gradient(); grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            colL.color = grad;
            var pr = dust.GetComponent<ParticleSystemRenderer>(); if (matDust != null) pr.sharedMaterial = matDust; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // 燭台は、真ん中から売り台・寝床・通路へ歩く線と、着いた時に設備を見る線を避けて置く。
            // 南の 2 本はゲートの段の両わき（門柱のように）、北の 2 本は北の通路の両わき（着いた時のカメラの手前に入らない所）。
            foreach (var v in new[] { new Vector3(2.5f, 0, 6.7f), new Vector3(1.75f, 0, -2.45f), new Vector3(-1.75f, 0, -2.45f), new Vector3(-2.5f, 0, 6.7f) })
            {
                Put(deco, "S2_Candelabra", v, 0f, Vector3.one);
                AddLight(lights, "Light_Candelabra", v + Vector3.up * 1.9f, new Color(1f, 0.72f, 0.42f), 8f, 4.5f).gameObject.AddComponent<SanctumCandleFlicker>();
            }
            // ── 小物（廃墟らしく、壁ぎわに寄せる）
            Put(deco, "S2_Crate", new Vector3(5.3f, 0, 3.3f), 20f, Vector3.one);
            Put(deco, "S2_Crate", new Vector3(5.3f, 0.7f, 3.3f), 345f, Vector3.one * 0.8f);
            Put(deco, "S2_Barrel", new Vector3(6.3f, 0, 2.4f), 0f, Vector3.one);
            Put(deco, "S2_Shelf", new Vector3(4.6f, 0, 5.06f), 225f, Vector3.one);
            Put(deco, "S2_Urn", new Vector3(-6.2f, 0, 2.5f), 0f, Vector3.one * 0.9f);
            Put(deco, "S2_Books", new Vector3(-5.3f, 0, 3.6f), 20f, Vector3.one);
            Put(deco, "S2_Chair", new Vector3(-1.5f, 0, 6.7f), 170f, Vector3.one);
            Put(deco, "Tower_Rubble", new Vector3(6.6f, 0, -1.2f), 200f, Vector3.one * 1.2f);
            Put(deco, "Tower_StatueHead", new Vector3(3.6f, 0, 5.9f), 40f, Vector3.one * 1.5f);

            // ── 明かり
            var moon = new GameObject("MoonLight"); moon.transform.SetParent(lights, false);
            moon.transform.localPosition = new Vector3(0f, Apex - 0.6f, 0f); moon.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var ml = moon.AddComponent<Light>(); ml.type = LightType.Spot; ml.color = new Color(0.6f, 0.75f, 1f); ml.range = 16f; ml.spotAngle = 46f; ml.innerSpotAngle = 20f; ml.intensity = 40f; ml.shadows = LightShadows.Soft;
            AddLight(lights, "Light_Plot_bed", new Vector3(-4.6f, 2.2f, -2.0f), new Color(1f, 0.74f, 0.42f), 6.5f, 8f);   // 着いた所から設備が暗がりに沈まないよう強め
            AddLight(lights, "Light_Plot_storage", new Vector3(-3.7f, 2.2f, 3.7f), new Color(1f, 0.74f, 0.42f), 6f, 6f);   // チェストが暗がりに沈まないように
            AddLight(lights, "Light_Plot_shop", new Vector3(4.6f, 2.2f, -2.0f), new Color(1f, 0.74f, 0.42f), 6.5f, 8f);
            AddLight(lights, "Light_Gate", new Vector3(0f, 2.6f, -4.6f), new Color(0.72f, 0.38f, 1f), 6.5f, 5f);
            AddLight(lights, "Light_Fill", new Vector3(0f, 6.2f, 0f), new Color(0.45f, 0.5f, 0.7f), 16f, 1.5f);

            // ── 出撃のゲートと到着地点の目印
            var anchor = Mark(start, "GatewayAnchor", new Vector3(0f, 0f, -(A - 1.9f)), 0f);
            Mark(start, "ArrivalPoint", new Vector3(0f, 0.1f, 4.2f), 180f);

            // ── 通路と奥の部屋（アーチの表を八角形の線に合わせる）
            var ps = root.transform.Find("Passages"); var ws = root.transform.Find("Wings");
            float ap = A + ArchDepth;
            SetPos(ps, "Passage_north", new Vector3(0, 0, ap)); SetPos(ps, "Passage_east", new Vector3(ap, 0, 0)); SetPos(ps, "Passage_west", new Vector3(-ap, 0, 0));
            SetPos(ws, "Wing_east", new Vector3(ap, 0, 0)); SetPos(ws, "Wing_west", new Vector3(-ap, 0, 0)); SetPos(ws, "Wing_north", new Vector3(0, 0, ap + 9.7f));
            // 塞いだ通路の向こうが外（青い空）に抜けて見えないよう、蓋の後ろに黒い板を置く
            foreach (Transform passage in ps)
            {
                var seal = passage.Find("Seal");
                if (seal == null) continue;
                var old = seal.Find("DarkBacking"); if (old != null) Object.DestroyImmediate(old.gameObject);
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.name = "DarkBacking"; Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(seal, false); q.transform.localPosition = new Vector3(0f, 2.2f, -0.35f); q.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); q.transform.localScale = new Vector3(4.6f, 4.6f, 1f);
                var mr = q.GetComponent<MeshRenderer>(); mr.sharedMaterial = matVoid; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // 塞いだ通路の奥から漏れる光（この先に何かある、と思わせる）。北＝冷たい青、東＝工房の火の色
                var oldGlow = seal.Find("TeaseGlow"); if (oldGlow != null) Object.DestroyImmediate(oldGlow.gameObject);
                if (passage.name == "Passage_north" || passage.name == "Passage_east")
                {
                    bool north = passage.name == "Passage_north";
                    var gl = AddLight(seal, "TeaseGlow", new Vector3(0f, 1.6f, 0.1f), north ? new Color(0.45f, 0.65f, 1f) : new Color(1f, 0.55f, 0.25f), 5f, north ? 4f : 3f);
                    gl.gameObject.AddComponent<SanctumCandleFlicker>().amount = north ? 0.08f : 0.22f;
                }
            }
            // ── 奥の部屋の天井（開けた時に外が見えないように）。東西＝平らな石の天井、北の大広間＝高い天井
            foreach (Transform wing in ws)
            {
                var oldC = wing.Find("WingCeiling"); if (oldC != null) Object.DestroyImmediate(oldC.gameObject);
                bool north = wing.name == "Wing_north";
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.name = "WingCeiling"; Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(wing, false);
                q.transform.localPosition = north ? new Vector3(0f, 7.4f, 0f) : new Vector3(0f, 3.72f, 4f);
                q.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                q.transform.localScale = north ? new Vector3(24f, 24f, 1f) : new Vector3(13.5f, 9.5f, 1f);
                var mr = q.GetComponent<MeshRenderer>(); mr.sharedMaterial = matVoid; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            // ── 塔ぜんたいを黒い箱で包む。壁の継ぎ目や奥の部屋のすき間から、外（カメラの青い背景）が筋になって見えるのを防ぐ
            {
                var oldShell = root.transform.Find("VoidShell"); if (oldShell != null) Object.DestroyImmediate(oldShell.gameObject);
                var vs = new GameObject("VoidShell").transform; vs.SetParent(root.transform, false);
                var vc = new Vector3(0f, 0f, 8f); const float half = 42f, topY = 14f;
                var vp = new[] { vc + new Vector3(0, 7f, half), vc + new Vector3(half, 7f, 0), vc + new Vector3(0, 7f, -half), vc + new Vector3(-half, 7f, 0), vc + new Vector3(0, topY, 0) };
                var vr = new[] { Quaternion.identity, Quaternion.Euler(0, 90, 0), Quaternion.Euler(0, 180, 0), Quaternion.Euler(0, 270, 0), Quaternion.Euler(-90, 0, 0) };
                for (int i = 0; i < 5; i++)
                {
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.name = "VoidWall"; Object.DestroyImmediate(q.GetComponent<Collider>());
                    q.transform.SetParent(vs, false); q.transform.localPosition = vp[i]; q.transform.localRotation = vr[i];
                    q.transform.localScale = i == 4 ? new Vector3(half * 2f, half * 2f, 1f) : new Vector3(half * 2f, 30f, 1f);
                    var mr = q.GetComponent<MeshRenderer>(); mr.sharedMaterial = matVoid; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                }
            }
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        AssetDatabase.SaveAssets();
        Debug.Log("[SanctumWideBuilder] 広い塔を組み直した");
    }

    // ───────────────────────── 素材をしまう木の箱

    /// <summary>
    /// 板を組んだ木の箱を作って、ふたの軸（奥の上の辺）を返す。大きさは 幅 1.5 × 奥行 0.95 × 高さ 0.8（＋ふた）。
    /// 板は Unity の立方体。長い向きをいつも立方体の x にして置く（木目の絵が板の長さに沿う）。
    /// </summary>
    static Transform BuildStorageBox(Transform plot)
    {
        var mats = new Material[3];
        for (int i = 0; i < 3; i++)
        {
            int n = i + 1;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/RogueAI/Items/Textures/StorageBox_Plank" + n + ".png");
            mats[i] = Asset("M_StorageBoxWood" + n + ".mat", () => new Material(Shader.Find("Universal Render Pipeline/Lit")));
            mats[i].SetTexture("_BaseMap", tex); mats[i].SetColor("_BaseColor", new Color(0.86f, 0.80f, 0.74f));   // 部屋の石と並べて浮かないよう、少しくすませる
            if (mats[i].HasProperty("_Smoothness")) mats[i].SetFloat("_Smoothness", 0.08f);
            EditorUtility.SetDirty(mats[i]);
        }
        // 枠（柱・上下の枠・すじかい・ふたの桟）は板より一段暗くして、箱の作りが読めるようにする
        var frameTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/RogueAI/Items/Textures/StorageBox_Plank2.png");
        var matFrame = Asset("M_StorageBoxFrame.mat", () => new Material(Shader.Find("Universal Render Pipeline/Lit")));
        matFrame.SetTexture("_BaseMap", frameTex); matFrame.SetColor("_BaseColor", new Color(0.58f, 0.50f, 0.43f));
        if (matFrame.HasProperty("_Smoothness")) matFrame.SetFloat("_Smoothness", 0.08f);
        EditorUtility.SetDirty(matFrame);
        var matDark = Asset("M_StorageBoxInside.mat", () => { var m = new Material(Shader.Find("Universal Render Pipeline/Lit")); m.SetColor("_BaseColor", new Color(0.09f, 0.065f, 0.045f)); if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f); return m; });

        const float W = 1.5f, D = 0.95f, Hb = 0.8f;      // 幅・奥行・本体の高さ
        const float T = 0.045f;                          // 板の厚み
        var look = new GameObject("ChestLook").transform; look.SetParent(plot, false);
        look.localPosition = new Vector3(0f, 0f, 0.4f);   // 開いたふたが、後ろの壁の柱に刺さらない所まで前へ出す
        var body = new GameObject("Body").transform; body.SetParent(look, false);
        int seq = 0;

        // 前後・左右の壁（横板 4 枚ずつ）
        const int rows = 4; const float gap = 0.008f; float ph = (Hb - gap * (rows - 1)) / rows;
        for (int r = 0; r < rows; r++)
        {
            float y = ph * 0.5f + r * (ph + gap);
            Plank(body, "Front", new Vector3(0, y, D * 0.5f - T * 0.5f), Quaternion.identity, new Vector3(W - 0.1f, ph, T), mats[seq++ % 3]);
            Plank(body, "Back", new Vector3(0, y, -D * 0.5f + T * 0.5f), Quaternion.identity, new Vector3(W - 0.1f, ph, T), mats[seq++ % 3]);
            Plank(body, "Left", new Vector3(-W * 0.5f + T * 0.5f, y, 0), Quaternion.Euler(0, 90, 0), new Vector3(D - 0.1f, ph, T), mats[seq++ % 3]);
            Plank(body, "Right", new Vector3(W * 0.5f - T * 0.5f, y, 0), Quaternion.Euler(0, 90, 0), new Vector3(D - 0.1f, ph, T), mats[seq++ % 3]);
        }
        // 角の柱（少し外へ出す）
        const float post = 0.1f;
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sz in new[] { -1f, 1f })
                Plank(body, "Post", new Vector3(sx * (W * 0.5f - post * 0.5f + 0.012f), Hb * 0.5f, sz * (D * 0.5f - post * 0.5f + 0.012f)), Quaternion.Euler(0, 0, 90), new Vector3(Hb, post, post), matFrame);
        // 上下の枠（前と左右）と、右の面のすじかい
        const float rail = 0.085f, proud = 0.022f;
        foreach (var yy in new[] { rail * 0.5f, Hb - rail * 0.5f })
        {
            Plank(body, "RailFront", new Vector3(0, yy, D * 0.5f + proud * 0.5f), Quaternion.identity, new Vector3(W - post * 2f + 0.02f, rail, proud), matFrame);
            foreach (var sx in new[] { -1f, 1f })
                Plank(body, "RailSide", new Vector3(sx * (W * 0.5f + proud * 0.5f), yy, 0), Quaternion.Euler(0, 90, 0), new Vector3(D - post * 2f + 0.02f, rail, proud), matFrame);
        }
        float braceLen = Mathf.Sqrt((D - post * 2f) * (D - post * 2f) + (Hb - rail * 2f) * (Hb - rail * 2f));
        float braceAng = Mathf.Atan2(Hb - rail * 2f, D - post * 2f) * Mathf.Rad2Deg;
        foreach (var sx in new[] { -1f, 1f })
            Plank(body, "Brace", new Vector3(sx * (W * 0.5f + proud * 0.5f), Hb * 0.5f, 0), Quaternion.Euler(0, 90, 0) * Quaternion.Euler(0, 0, sx * braceAng), new Vector3(braceLen, 0.075f, proud), matFrame);
        // 底と、中の暗がり
        Plank(body, "Bottom", new Vector3(0, 0.025f, 0), Quaternion.identity, new Vector3(W - 0.06f, 0.05f, D - 0.06f), mats[seq++ % 3]);
        Plank(body, "Inside", new Vector3(0, 0.3f, 0), Quaternion.identity, new Vector3(W - T * 2f - 0.01f, 0.5f, D - T * 2f - 0.01f), matDark);
        // 通り抜けられないように、箱の形の当たり
        var solid = body.gameObject.AddComponent<BoxCollider>(); solid.center = new Vector3(0, Hb * 0.5f, 0); solid.size = new Vector3(W, Hb, D);

        // ふた: 奥の上の辺が軸。板 5 枚＋上の桟 2 本＋前のふち
        var hinge = new GameObject("LidHinge").transform; hinge.SetParent(look, false); hinge.localPosition = new Vector3(0, Hb + 0.004f, -D * 0.5f);
        const int lidRows = 5; const float lidT = 0.04f, over = 0.03f; float lw = (D + over * 2f - gap * (lidRows - 1)) / lidRows;
        for (int r = 0; r < lidRows; r++)
            Plank(hinge, "LidPlank", new Vector3(0, lidT * 0.5f, -over + lw * 0.5f + r * (lw + gap)), Quaternion.identity, new Vector3(W + over * 2f, lidT, lw), mats[seq++ % 3]);
        foreach (var sx in new[] { -1f, 1f })
            Plank(hinge, "LidBatten", new Vector3(sx * (W * 0.5f - 0.2f), lidT + 0.014f, D * 0.5f), Quaternion.Euler(0, 90, 0), new Vector3(D + over * 2f - 0.04f, 0.028f, 0.095f), matFrame);
        Plank(hinge, "LidLip", new Vector3(0, -0.02f, D + over - 0.012f), Quaternion.identity, new Vector3(W + over * 2f, 0.075f, 0.024f), matFrame);
        return hinge;
    }

    static void Plank(Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos; go.transform.localRotation = rot; go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    static void SetRotY(Transform parent, string name, float rotY)
    {
        var t = parent.Find(name);
        if (t != null) t.localRotation = Quaternion.Euler(0f, rotY, 0f);
    }

    static void SetPos(Transform parent, string name, Vector3 pos)
    {
        var t = parent != null ? parent.Find(name) : null;
        if (t != null) t.localPosition = pos;
    }

    static Transform Mark(Transform parent, string name, Vector3 pos, float rotY)
    {
        var t = parent.Find(name);
        if (t == null) { t = new GameObject(name).transform; t.SetParent(parent, false); }
        t.localPosition = pos; t.localRotation = Quaternion.Euler(0f, rotY, 0f);
        return t;
    }

    static Vector3[] Octagon(float a, float c, float y) => new[]
    {
        new Vector3(c, y, a), new Vector3(a, y, c), new Vector3(a, y, -c), new Vector3(c, y, -a),
        new Vector3(-c, y, -a), new Vector3(-a, y, -c), new Vector3(-a, y, c), new Vector3(-c, y, a),
    };

    static Mesh BuildFloorMesh()
    {
        var mesh = Asset("Floor_StartWide.asset", () => new Mesh { name = "Floor_StartWide" });
        var ring = Octagon(A + 1.15f, 2.1f, 0f);
        var v = new List<Vector3> { Vector3.zero }; v.AddRange(ring);
        var t = new List<int>();
        for (int i = 1; i <= 8; i++) { t.Add(0); t.Add(i); t.Add(i == 8 ? 1 : i + 1); }
        var uv = new Vector2[v.Count]; var n = new Vector3[v.Count];
        for (int i = 0; i < v.Count; i++) { uv[i] = new Vector2(v[i].x * 0.25f, v[i].z * 0.25f); n[i] = Vector3.up; }
        mesh.Clear(); mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.uv = uv; mesh.normals = n; mesh.RecalculateTangents(); mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    // 壁の上端の八角形 → 一回り小さい八角形（てっぺん）へすぼまる円蓋。内側（下）から見える向き。
    static Mesh BuildCeilingMesh()
    {
        var mesh = Asset("Ceiling_StartWide.asset", () => new Mesh { name = "Ceiling_StartWide" });
        var lo = Octagon(A + 0.4f, 2.2f, Top - 0.05f);
        var hi = Octagon(1.9f, 0.8f, Apex);
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        for (int i = 0; i < 8; i++)
        {
            int j = (i + 1) % 8; int b = v.Count;
            v.Add(lo[i]); v.Add(lo[j]); v.Add(hi[j]); v.Add(hi[i]);
            float w = (lo[j] - lo[i]).magnitude * 0.25f, h = (hi[i] - lo[i]).magnitude * 0.25f;
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(w, 0)); uv.Add(new Vector2(w, h)); uv.Add(new Vector2(0, h));
            // 下から見て表になる向き
            t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b); t.Add(b + 2); t.Add(b + 3);
        }
        // てっぺんの蓋（月の窓の周り）
        int c0 = v.Count; v.Add(new Vector3(0, Apex, 0)); uv.Add(new Vector2(0.5f, 0.5f));
        for (int i = 0; i < 8; i++) { v.Add(hi[i]); uv.Add(new Vector2(hi[i].x * 0.25f, hi[i].z * 0.25f)); }
        for (int i = 0; i < 8; i++) { t.Add(c0); t.Add(c0 + 1 + i); t.Add(c0 + 1 + (i + 1) % 8); }
        mesh.Clear(); mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.SetUVs(0, uv); mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
        // 向きを確かめる: 法線が下（部屋の中）を向いていなければ裏返す
        if (mesh.normals.Length > 0 && mesh.normals[0].y > 0f)
        {
            var tri = mesh.triangles; for (int i = 0; i < tri.Length; i += 3) { int tmp = tri[i + 1]; tri[i + 1] = tri[i + 2]; tri[i + 2] = tmp; }
            mesh.triangles = tri; mesh.RecalculateNormals(); mesh.RecalculateTangents();
        }
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    static Mesh BuildDiscMesh()
    {
        var mesh = Asset("Disc_StartWide.asset", () => new Mesh { name = "Disc_StartWide" });
        const int seg = 32; var v = new List<Vector3> { Vector3.zero }; var t = new List<int>();
        for (int i = 0; i < seg; i++) { float a = i / (float)seg * Mathf.PI * 2f; v.Add(new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a))); }
        for (int i = 0; i < seg; i++) { t.Add(0); t.Add(1 + i); t.Add(1 + (i + 1) % seg); }
        mesh.Clear(); mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    // 絨毯を縁取る平たい輪（上向き）
    static Mesh BuildRingMesh(string file, float r0, float r1)
    {
        var mesh = Asset(file, () => new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(file) });
        const int seg = 64;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = i / (float)seg * Mathf.PI * 2f; float s = Mathf.Sin(a), c = Mathf.Cos(a);
            v.Add(new Vector3(s * r0, 0f, c * r0)); uv.Add(new Vector2(i / (float)seg * 12f, 0f));
            v.Add(new Vector3(s * r1, 0f, c * r1)); uv.Add(new Vector2(i / (float)seg * 12f, 1f));
        }
        for (int i = 0; i < seg; i++) { int b = i * 2; t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b + 2); t.Add(b + 1); t.Add(b + 3); }
        mesh.Clear(); mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0); mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
        if (mesh.normals[0].y < 0f) { var tri = mesh.triangles; for (int i = 0; i < tri.Length; i += 3) { int tmp = tri[i + 1]; tri[i + 1] = tri[i + 2]; tri[i + 2] = tmp; } mesh.triangles = tri; mesh.RecalculateNormals(); }
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    // 月の窓から床へ落ちる光の筋（上が濃く、下と外側へ消える円錐）
    static Mesh BuildShaftMesh()
    {
        var mesh = Asset("MoonShaft_StartWide.asset", () => new Mesh { name = "MoonShaft_StartWide" });
        const int seg = 24; float yTop = Apex - 0.4f, rTop = 1.0f, rBot = 2.3f;
        var v = new List<Vector3>(); var col = new List<Color>(); var uv = new List<Vector2>(); var t = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = i / (float)seg * Mathf.PI * 2f; float cx = Mathf.Cos(a), cz = Mathf.Sin(a);
            v.Add(new Vector3(cx * rTop, yTop, cz * rTop)); col.Add(new Color(1, 1, 1, 0.018f)); uv.Add(new Vector2(i / (float)seg, 1));
            v.Add(new Vector3(cx * rBot, 0.05f, cz * rBot)); col.Add(new Color(1, 1, 1, 0f)); uv.Add(new Vector2(i / (float)seg, 0));
        }
        for (int i = 0; i < seg; i++) { int b = i * 2; t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b + 1); t.Add(b + 2); t.Add(b + 3); }
        mesh.Clear(); mesh.SetVertices(v); mesh.SetColors(col); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }
}
#endif
